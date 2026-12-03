using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>Parameters of the Solana valuation rules (published on the methodology page).</summary>
public sealed record ValuationSettings
{
    public static ValuationSettings Default { get; } = new ValuationSettings();

    /// <summary>Onchain DEX price is used as reference only if the token has at least this much DEX liquidity.</summary>
    public double OnchainFallbackMinLiquidityUsd { get; init; } = 5_000;

    /// <summary>"Price anomaly" when the onchain price deviates from the reference price by more than this.</summary>
    public double AnomalyThreshold { get; init; } = 0.20;

    /// <summary>Tolerance before capping: Solana value may exceed the coin's global market cap by this much (timing, rounding).</summary>
    public double CapTolerance { get; init; } = 0.05;
}

/// <summary>Market inputs of one Solana token, as fetched by the market sync.</summary>
/// <param name="SolanaSupply">Normalized total supply of the SPL mint (onchain).</param>
/// <param name="OnchainPriceUsd">Price derived from Solana DEX pools (unreliable when pools are nearly empty).</param>
/// <param name="LiquidityUsd">Total DEX reserve of the token's pools on Solana.</param>
/// <param name="CoinPriceUsd">CoinGecko aggregated price of the token's coin id (/coins/markets).</param>
/// <param name="CoinMarketCapUsd">CoinGecko global (all chains, circulating) market cap of the coin.</param>
/// <param name="RwaPriceUsd">Aggregated tokenized price of the underlying RWA (/rwas/markets).</param>
public readonly record struct ValuationInput(
    double? SolanaSupply,
    double? OnchainPriceUsd,
    double? LiquidityUsd,
    double? CoinPriceUsd,
    double? CoinMarketCapUsd,
    double? RwaPriceUsd);

/// <param name="ReferencePriceUsd">Price used to value the token.</param>
/// <param name="ReferencePriceSource">Where <paramref name="ReferencePriceUsd"/> comes from.</param>
/// <param name="RawValueUsd">Solana supply × reference price, before capping.</param>
/// <param name="SolanaValueUsd">Value shown for the token: raw value, or the global market cap when capped.</param>
/// <param name="Status">Trust level of <paramref name="SolanaValueUsd"/>.</param>
/// <param name="PriceDeviation">|onchain − reference| / reference, when both exist and the reference is not the onchain price.</param>
/// <param name="PriceAnomaly">True when <paramref name="PriceDeviation"/> exceeds the anomaly threshold.</param>
public readonly record struct ValuationResult(
    double? ReferencePriceUsd,
    ReferencePriceSource ReferencePriceSource,
    double? RawValueUsd,
    double? SolanaValueUsd,
    ValueStatus Status,
    double? PriceDeviation,
    bool PriceAnomaly)
{
    /// <summary>Value that may be summed into totals and used for ratios (null when unverified or missing).</summary>
    public double? TrustedValueUsd
    {
        get
        {
            if (Status.CountsInTotals())
            {
                return SolanaValueUsd;
            }

            return null;
        }
    }
}

public static class ValueStatusExtensions
{
    /// <summary>Only verified values (Ok or Capped) enter market totals and liquidity ratios.</summary>
    public static bool CountsInTotals(this ValueStatus status)
    {
        return status == ValueStatus.Ok || status == ValueStatus.Capped;
    }
}

/// <summary>
/// Values a token on Solana. Rules from the data POC (decisions D2, D2b, D3):
/// <list type="number">
/// <item><b>Reference price</b>: CoinGecko coin price, else aggregated RWA price, else onchain DEX price
/// only if DEX liquidity ≥ <see cref="ValuationSettings.OnchainFallbackMinLiquidityUsd"/>. The onchain price alone is
/// not trusted: nearly empty pools produce absurd prices (e.g. $839,422 for a $106 share).</item>
/// <item><b>Value</b> = Solana supply × reference price. Not the onchain <c>market_cap_usd</c>, which is the
/// coin's global, all-chain market cap.</item>
/// <item><b>Cap</b>: the Solana value cannot exceed the coin's global circulating market cap (Solana total supply
/// can include pre-minted or bridge inventory). Without a global market cap the value is <i>Unverified</i>
/// and excluded from totals.</item>
/// <item><b>Price anomaly</b> when the onchain price deviates from the reference by more than
/// <see cref="ValuationSettings.AnomalyThreshold"/>.</item>
/// </list>
/// </summary>
public static class ValuationService
{
    public static ValuationResult Value(ValuationInput input, ValuationSettings? settings = null)
    {
        ValuationSettings s = settings ?? ValuationSettings.Default;

        (double? referencePrice, ReferencePriceSource source) = SelectReferencePrice(input, s);

        // The deviation only makes sense when the reference is not the onchain price itself.
        double? deviation = null;
        double? onchain = Positive(input.OnchainPriceUsd);
        bool referenceIsAggregated = source == ReferencePriceSource.Coin || source == ReferencePriceSource.Rwa;
        if (referenceIsAggregated && onchain != null)
        {
            deviation = Math.Abs(onchain.Value - referencePrice!.Value) / referencePrice.Value;
        }

        bool anomaly = deviation != null && deviation.Value > s.AnomalyThreshold;

        double? supply = Positive(input.SolanaSupply);
        if (supply == null || referencePrice == null)
        {
            return new ValuationResult(referencePrice, source, null, null, ValueStatus.NoData, deviation, anomaly);
        }

        double raw = supply.Value * referencePrice.Value;

        double? globalCap = Positive(input.CoinMarketCapUsd);
        if (globalCap == null)
        {
            return new ValuationResult(referencePrice, source, raw, raw, ValueStatus.Unverified, deviation, anomaly);
        }

        if (raw > globalCap.Value * (1 + s.CapTolerance))
        {
            return new ValuationResult(referencePrice, source, raw, globalCap.Value, ValueStatus.Capped, deviation, anomaly);
        }

        return new ValuationResult(referencePrice, source, raw, raw, ValueStatus.Ok, deviation, anomaly);
    }

    private static (double? Price, ReferencePriceSource Source) SelectReferencePrice(ValuationInput input, ValuationSettings s)
    {
        double? coin = Positive(input.CoinPriceUsd);
        if (coin != null)
        {
            return (coin, ReferencePriceSource.Coin);
        }

        double? rwa = Positive(input.RwaPriceUsd);
        if (rwa != null)
        {
            return (rwa, ReferencePriceSource.Rwa);
        }

        double? onchain = Positive(input.OnchainPriceUsd);
        bool enoughLiquidity = input.LiquidityUsd != null && input.LiquidityUsd.Value >= s.OnchainFallbackMinLiquidityUsd;
        if (onchain != null && enoughLiquidity)
        {
            return (onchain, ReferencePriceSource.Onchain);
        }

        return (null, ReferencePriceSource.None);
    }

    /// <summary>Returns the value when it is a finite number greater than zero, otherwise null.</summary>
    private static double? Positive(double? value)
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
}
