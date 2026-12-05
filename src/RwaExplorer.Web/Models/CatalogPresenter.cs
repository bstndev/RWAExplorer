using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Pools;
using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Web.Models;

/// <summary>Turns catalog data into what the token, RWA and issuer views display. Pure.</summary>
public static class CatalogPresenter
{
    /// <summary>
    /// The liquidity badge of a token, with the reason of its class as tooltip. The reason is not stored: it is
    /// recomputed with the same inputs as the market sync (liquidity, 24h volume, verified value).
    /// </summary>
    public static LiquidityBadgeModel Badge(TokenStateRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        LiquidityAssessment assessment = LiquidityClassifier.Classify(row.LiquidityUsd, row.Volume24hUsd, row.TrustedValueUsd);
        if (assessment.Class != row.LiquidityClass)
        {
            // Thresholds changed since the snapshot: the stored class wins, with its general definition.
            return new LiquidityBadgeModel(row.LiquidityClass);
        }

        return new LiquidityBadgeModel(row.LiquidityClass, assessment.Reason);
    }

    /// <summary>Display name of a token: "NVDAX · NVIDIA xStock", or the RWA name when the token has neither.</summary>
    public static string TokenTitle(TokenStateRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        string symbol = CatalogFormat.Symbol(row.Symbol, "");
        if (symbol.Length > 0 && !string.IsNullOrWhiteSpace(row.Name))
        {
            return symbol + " · " + row.Name;
        }

        if (symbol.Length > 0)
        {
            return symbol;
        }

        if (!string.IsNullOrWhiteSpace(row.Name))
        {
            return row.Name;
        }

        return row.RwaName;
    }

    /// <summary>A chart series, x in Unix milliseconds; points whose value is missing stay null (a gap, never 0).</summary>
    public static ChartSeries Series(string label, IEnumerable<TokenHistoryPoint> points, Func<TokenHistoryPoint, double?> value)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(value);
        List<ChartPoint> chartPoints = points
            .Select(p => new ChartPoint(new DateTimeOffset(DateTime.SpecifyKind(p.AtUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds(), value(p)))
            .ToList();
        return new ChartSeries(label, chartPoints);
    }

    /// <summary>Issuers present in the rows, most tokens first; tokens without a known issuer come last.</summary>
    public static IReadOnlyList<FilterOption> IssuerOptions(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.IssuerId) ? MarketAggregator.UnknownKey : r.IssuerId, StringComparer.Ordinal)
            .Select(g => new FilterOption(g.Key, IssuerLabel(g.Key, g.First().IssuerName), g.Count()))
            .OrderBy(o => o.Value == MarketAggregator.UnknownKey ? 1 : 0)
            .ThenByDescending(o => o.Count)
            .ThenBy(o => o.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Asset types present in the rows, most tokens first.</summary>
    public static IReadOnlyList<FilterOption> AssetTypeOptions(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.AssetType) ? MarketAggregator.UnknownKey : r.AssetType.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            .Select(g => new FilterOption(g.Key, DisplayFormat.AssetType(g.Key), g.Count()))
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The four liquidity classes, in the order of the legend, with their token counts.</summary>
    public static IReadOnlyList<FilterOption> ClassOptions(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<TokenStateRow> all = rows.ToList();
        var classes = new[] { LiquidityClass.Tradable, LiquidityClass.Thin, LiquidityClass.Illiquid, LiquidityClass.NoData };
        return classes
            .Select(c => new FilterOption(TokenCatalog.ClassKey(c), LiquidityText.Label(c), all.Count(r => r.LiquidityClass == c)))
            .ToList();
    }

    /// <summary>
    /// Price of the token in a pool. The API gives the price of the pool's base token, which is the other asset when
    /// the token is the quote side ("SI / NVDAx"): the base is recognised from the pool name ("NVDAx / USDC").
    /// Null when the token is not the base, or the name does not tell.
    /// </summary>
    public static double? PoolPrice(TokenPool pool, string? tokenSymbol)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (string.IsNullOrWhiteSpace(pool.Name) || string.IsNullOrWhiteSpace(tokenSymbol))
        {
            return null;
        }

        int separator = pool.Name.IndexOf(" / ", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return null;
        }

        string baseSymbol = pool.Name.Substring(0, separator).Trim();
        if (string.Equals(baseSymbol, tokenSymbol.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return pool.PriceUsd;
        }

        return null;
    }

    public static string IssuerLabel(string issuerId, string? issuerName)
    {
        if (issuerId == MarketAggregator.UnknownKey)
        {
            return "Unknown issuer";
        }

        if (string.IsNullOrWhiteSpace(issuerName))
        {
            return issuerId;
        }

        return issuerName;
    }

    /// <summary>
    /// Why an RWA without stored depth shows "n/a": none of its Solana versions has the DEX liquidity the depth needs
    /// (so it is never fetched), or it simply has not been fetched yet.
    /// </summary>
    public static string MissingDepthReason(IEnumerable<RwaVersion> versions, double minLiquidityUsd)
    {
        if (!TooThinForDepth(versions, minLiquidityUsd))
        {
            return "No depth has been fetched yet.";
        }

        return "No Solana version has " + DisplayFormat.UsdRound(minLiquidityUsd)
            + " of DEX liquidity: too thin for the cost of a 2% move to mean anything.";
    }

    /// <summary>True when no Solana version of the RWA reaches the DEX liquidity its depth is fetched for.</summary>
    public static bool TooThinForDepth(IEnumerable<RwaVersion> versions, double minLiquidityUsd)
    {
        if (minLiquidityUsd <= 0)
        {
            return false;
        }

        return !versions.Any(v => (v.Token.UsableLiquidityUsd ?? 0) >= minLiquidityUsd);
    }
}
