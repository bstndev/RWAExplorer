using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>
/// State of one Solana token at a point in time (one snapshot), together with its RWA and issuer.
/// Input of the RWA × issuer matrix and of the report insights.
/// Numbers are copied from the snapshot as they are: a missing number stays null. The computed properties
/// below return null for numbers that cannot be used (negative, NaN or infinite).
/// </summary>
public sealed record TokenStateRow
{
    public required int TokenId { get; init; }

    /// <summary>SPL mint address of the token.</summary>
    public required string Mint { get; init; }

    public string? Symbol { get; init; }
    public string? Name { get; init; }

    public required string RwaId { get; init; }
    public required string RwaName { get; init; }
    public required string RwaSymbol { get; init; }

    /// <summary>CoinGecko asset type of the RWA (stock, etf, commodity…), when known.</summary>
    public string? AssetType { get; init; }

    public string? IssuerId { get; init; }
    public string? IssuerName { get; init; }

    /// <summary>When the catalog first saw the token.</summary>
    public DateTime FirstSeenAtUtc { get; init; }

    /// <summary>Time of the snapshot the market numbers come from.</summary>
    public DateTime SnapshotAtUtc { get; init; }

    /// <summary>Price used to value the token (aggregated CoinGecko price when available).</summary>
    public double? ReferencePriceUsd { get; init; }

    /// <summary>Price of the token on Solana DEXs.</summary>
    public double? OnchainPriceUsd { get; init; }

    /// <summary>Value of the token on Solana; only trusted when <see cref="ValueStatus"/> is Ok or Capped.</summary>
    public double? SolanaValueUsd { get; init; }

    public ValueStatus ValueStatus { get; init; }

    /// <summary>Total DEX liquidity of the token on Solana.</summary>
    public double? LiquidityUsd { get; init; }

    public LiquidityClass LiquidityClass { get; init; }
    public double? Volume24hUsd { get; init; }

    /// <summary>24-hour price change of the token's CoinGecko coin, in percent (2.5 = +2.5 %).</summary>
    public double? PriceChange24hPct { get; init; }

    /// <summary>True when the onchain price is far from the reference price.</summary>
    public bool PriceAnomaly { get; init; }

    /// <summary>Price to show: the reference price when usable, otherwise the onchain price, otherwise null.</summary>
    public double? PriceUsd
    {
        get
        {
            double? reference = Numbers.Positive(ReferencePriceUsd);
            if (reference != null)
            {
                return reference;
            }

            return Numbers.Positive(OnchainPriceUsd);
        }
    }

    /// <summary>The Solana value when it is verified (status Ok or Capped) and usable, otherwise null.</summary>
    public double? TrustedValueUsd
    {
        get
        {
            if (!ValueStatus.CountsInTotals())
            {
                return null;
            }

            return Numbers.NonNegative(SolanaValueUsd);
        }
    }

    /// <summary>The DEX liquidity when it is a usable number, otherwise null.</summary>
    public double? UsableLiquidityUsd
    {
        get { return Numbers.NonNegative(LiquidityUsd); }
    }

    /// <summary>Short name for sentences: the upper-cased token symbol, else the token name, else the RWA name.</summary>
    public string Label
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Symbol))
            {
                return Symbol.Trim().ToUpperInvariant();
            }

            if (!string.IsNullOrWhiteSpace(Name))
            {
                return Name;
            }

            return RwaName;
        }
    }

    /// <summary>The subset of this row used by <see cref="MarketAggregator"/>.</summary>
    public TokenMarketRow ToMarketRow()
    {
        return new TokenMarketRow(
            TokenId, RwaId, AssetType, IssuerId, SolanaValueUsd, ValueStatus, LiquidityUsd, LiquidityClass, Volume24hUsd);
    }
}

/// <summary>Validation of numbers coming from the API: unusable values become null, never 0.</summary>
internal static class Numbers
{
    /// <summary>The value when it is finite and ≥ 0, otherwise null.</summary>
    public static double? NonNegative(double? value)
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

    /// <summary>The value when it is finite and &gt; 0, otherwise null.</summary>
    public static double? Positive(double? value)
    {
        if (value == null)
        {
            return null;
        }

        double v = value.Value;
        if (v > 0 && double.IsFinite(v))
        {
            return v;
        }

        return null;
    }

    /// <summary>The value when it is finite (any sign), otherwise null.</summary>
    public static double? Finite(double? value)
    {
        if (value == null)
        {
            return null;
        }

        if (double.IsFinite(value.Value))
        {
            return value;
        }

        return null;
    }

    /// <summary>Sum of the known values; null when none is known (an unknown total is not 0).</summary>
    public static double? SumOrNull(IEnumerable<double?> values)
    {
        double sum = 0;
        bool any = false;
        foreach (double? value in values)
        {
            if (value != null)
            {
                sum += value.Value;
                any = true;
            }
        }

        if (any)
        {
            return sum;
        }

        return null;
    }
}
