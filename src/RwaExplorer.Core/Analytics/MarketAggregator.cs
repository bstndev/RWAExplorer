using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>Latest market state of one Solana token: the input of <see cref="MarketAggregator"/>.</summary>
/// <param name="AssetType">CoinGecko asset type of the token's RWA (stock, etf, commodity…), when known.</param>
/// <param name="IssuerId">Issuer of the token, when known.</param>
/// <param name="SolanaValueUsd">Value of the token on Solana; only counted when <paramref name="ValueStatus"/> is Ok or Capped.</param>
/// <param name="LiquidityUsd">Total DEX liquidity of the token on Solana.</param>
public readonly record struct TokenMarketRow(
    int TokenId,
    string RwaId,
    string? AssetType,
    string? IssuerId,
    double? SolanaValueUsd,
    ValueStatus ValueStatus,
    double? LiquidityUsd,
    LiquidityClass LiquidityClass,
    double? Volume24hUsd = null);

/// <summary>Totals of a group of tokens (everything, one asset type, one issuer or one RWA).</summary>
/// <param name="Key">Group id (asset type, issuer id or RWA id); <see cref="MarketAggregator.UnknownKey"/> when missing.</param>
/// <param name="ValueUsd">Sum of the verified values (status Ok or Capped): the only values that enter totals.</param>
/// <param name="LiquidityUsd">Sum of the DEX liquidity of every token of the group.</param>
/// <param name="VerifiedLiquidityUsd">DEX liquidity of the tokens whose value is verified: the numerator of the ratio.</param>
/// <param name="Volume24hUsd">Sum of the 24 h DEX volume of the group; null when no token has a known volume.</param>
/// <param name="TokensWithoutTrustedValue">Tokens left out of <paramref name="ValueUsd"/> (value unverified or unknown).</param>
public sealed record MarketAggregate(
    string Key,
    int TokenCount,
    int RwaCount,
    int IssuerCount,
    double ValueUsd,
    double LiquidityUsd,
    double VerifiedLiquidityUsd,
    int TokensWithoutTrustedValue,
    int TradableCount,
    int ThinCount,
    int IlliquidCount,
    int NoLiquidityDataCount,
    double? Volume24hUsd = null)
{
    /// <summary>
    /// Verified DEX liquidity / verified value. Null when there is no verified value.
    /// Both sides cover the same tokens, so a token with an unverified value cannot inflate the ratio.
    /// </summary>
    public double? LiquidityRatio
    {
        get
        {
            if (ValueUsd > 0)
            {
                return VerifiedLiquidityUsd / ValueUsd;
            }

            return null;
        }
    }
}

/// <summary>Aggregates behind the dashboard and the lists.</summary>
/// <param name="Totals">Whole market.</param>
/// <param name="ByAssetType">One entry per asset type, largest value first.</param>
/// <param name="ByIssuer">One entry per issuer, largest value first.</param>
/// <param name="ByRwa">One entry per RWA, largest value first.</param>
/// <param name="MultiIssuerRwaCount">RWAs that exist on Solana in versions from 2 or more different issuers.</param>
public sealed record MarketSummary(
    MarketAggregate Totals,
    IReadOnlyList<MarketAggregate> ByAssetType,
    IReadOnlyList<MarketAggregate> ByIssuer,
    IReadOnlyList<MarketAggregate> ByRwa,
    int MultiIssuerRwaCount);

/// <summary>
/// Sums the latest token states by asset type, issuer and RWA. Pure and deterministic.
/// Rules: only verified values (Ok or Capped) are summed; missing, negative, NaN or infinite numbers count as absent;
/// groups are sorted by value (largest first), then by key, so equal inputs always give the same order.
/// </summary>
public static class MarketAggregator
{
    /// <summary>Key of the group of tokens whose asset type or issuer is not known.</summary>
    public const string UnknownKey = "unknown";

    /// <summary>Key of the group that holds the whole market.</summary>
    public const string AllKey = "all";

    public static MarketSummary Summarize(IEnumerable<TokenMarketRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<TokenMarketRow> all = rows.ToList();

        MarketAggregate totals = Aggregate(AllKey, all);
        List<MarketAggregate> byAssetType = GroupBy(all, r => KeyOrUnknown(r.AssetType));
        List<MarketAggregate> byIssuer = GroupBy(all, r => KeyOrUnknown(r.IssuerId));
        List<MarketAggregate> byRwa = GroupBy(all, r => r.RwaId);

        int multiIssuer = byRwa.Count(a => a.IssuerCount >= 2);
        return new MarketSummary(totals, byAssetType, byIssuer, byRwa, multiIssuer);
    }

    private static List<MarketAggregate> GroupBy(List<TokenMarketRow> rows, Func<TokenMarketRow, string> keyOf)
    {
        return rows
            .GroupBy(keyOf, StringComparer.Ordinal)
            .Select(g => Aggregate(g.Key, g))
            .OrderByDescending(a => a.ValueUsd)
            .ThenBy(a => a.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static MarketAggregate Aggregate(string key, IEnumerable<TokenMarketRow> rows)
    {
        var rwas = new HashSet<string>(StringComparer.Ordinal);
        var issuers = new HashSet<string>(StringComparer.Ordinal);
        int tokens = 0;
        double value = 0;
        double liquidity = 0;
        double verifiedLiquidity = 0;
        int withoutValue = 0;
        int tradable = 0;
        int thin = 0;
        int illiquid = 0;
        int noData = 0;
        double volume = 0;
        bool hasVolume = false;

        foreach (TokenMarketRow row in rows)
        {
            tokens++;
            rwas.Add(row.RwaId);
            if (!string.IsNullOrWhiteSpace(row.IssuerId))
            {
                issuers.Add(row.IssuerId);
            }

            double? tokenValue = TrustedValue(row);
            if (tokenValue == null)
            {
                withoutValue++;
            }
            else
            {
                value += tokenValue.Value;
            }

            double? tokenLiquidity = NonNegative(row.LiquidityUsd);
            if (tokenLiquidity != null)
            {
                liquidity += tokenLiquidity.Value;
                if (tokenValue != null)
                {
                    verifiedLiquidity += tokenLiquidity.Value;
                }
            }

            double? tokenVolume = NonNegative(row.Volume24hUsd);
            if (tokenVolume != null)
            {
                volume += tokenVolume.Value;
                hasVolume = true;
            }

            if (row.LiquidityClass == LiquidityClass.Tradable)
            {
                tradable++;
            }
            else if (row.LiquidityClass == LiquidityClass.Thin)
            {
                thin++;
            }
            else if (row.LiquidityClass == LiquidityClass.Illiquid)
            {
                illiquid++;
            }
            else
            {
                noData++;
            }
        }

        return new MarketAggregate(
            key, tokens, rwas.Count, issuers.Count, value, liquidity, verifiedLiquidity, withoutValue,
            tradable, thin, illiquid, noData, hasVolume ? volume : null);
    }

    /// <summary>The value when it counts in totals (status Ok or Capped) and is a usable number, otherwise null.</summary>
    private static double? TrustedValue(TokenMarketRow row)
    {
        if (!row.ValueStatus.CountsInTotals())
        {
            return null;
        }

        return NonNegative(row.SolanaValueUsd);
    }

    private static double? NonNegative(double? value)
    {
        if (value == null)
        {
            return null;
        }

        double v = value.Value;
        if (v >= 0 && double.IsFinite(v))
        {
            return v;
        }

        return null;
    }

    private static string KeyOrUnknown(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return UnknownKey;
        }

        return key;
    }
}
