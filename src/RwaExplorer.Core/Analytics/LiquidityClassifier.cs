using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>
/// Thresholds of the liquidity classes. Calibrated on real Solana RWA data (data POC, Dec 2026):
/// they are published as-is on the methodology page.
/// </summary>
public sealed record LiquidityThresholds
{
    public static LiquidityThresholds Default { get; } = new LiquidityThresholds();

    /// <summary>Minimum DEX liquidity (USD) to be Tradable.</summary>
    public double TradableMinLiquidityUsd { get; init; } = 50_000;

    /// <summary>Minimum liquidity / tokenized value ratio to be Tradable (when the value is known).</summary>
    public double TradableMinRatio { get; init; } = 0.02;

    /// <summary>Minimum DEX liquidity (USD) to be Thin rather than Illiquid.</summary>
    public double ThinMinLiquidityUsd { get; init; } = 5_000;

    /// <summary>Below this 24h DEX volume (USD) the token is Illiquid, whatever its pools hold.</summary>
    public double MinVolume24hUsd { get; init; } = 1_000;
}

/// <summary>Why a token got its class. The UI turns it into a sentence.</summary>
public enum LiquidityReason
{
    /// <summary>No DEX pool known for the token on Solana.</summary>
    NoPool = 0,
    /// <summary>24h volume below <see cref="LiquidityThresholds.MinVolume24hUsd"/>: nobody is actually trading.</summary>
    LowVolume = 1,
    /// <summary>DEX liquidity below <see cref="LiquidityThresholds.ThinMinLiquidityUsd"/>.</summary>
    LowLiquidity = 2,
    /// <summary>Liquidity between the Thin and Tradable thresholds.</summary>
    ModerateLiquidity = 3,
    /// <summary>Enough liquidity in absolute terms, but small compared with the tokenized value.</summary>
    LowRatio = 4,
    /// <summary>Enough liquidity, in absolute terms and relative to the tokenized value.</summary>
    Tradable = 5,
    /// <summary>Enough liquidity in absolute terms; tokenized value unknown, so the ratio could not be checked.</summary>
    TradableRatioUnknown = 6,
}

/// <param name="Class">Liquidity class.</param>
/// <param name="Ratio">DEX liquidity / Solana tokenized value, when the value is known.</param>
/// <param name="Reason">Rule that decided the class.</param>
public readonly record struct LiquidityAssessment(LiquidityClass Class, double? Ratio, LiquidityReason Reason);

/// <summary>
/// "Can you actually trade it?" — classifies a Solana token from its DEX liquidity, 24h DEX volume and
/// tokenized value. Pure and deterministic.
/// </summary>
/// <remarks>
/// Rules, evaluated in order:
/// <list type="number">
/// <item>No liquidity data (no pool) → <see cref="LiquidityClass.NoData"/>.</item>
/// <item>24h volume &lt; MinVolume24hUsd (missing volume counts as 0) → <see cref="LiquidityClass.Illiquid"/>.</item>
/// <item>Liquidity &lt; ThinMinLiquidityUsd → <see cref="LiquidityClass.Illiquid"/>.</item>
/// <item>Liquidity ≥ TradableMinLiquidityUsd and ratio ≥ TradableMinRatio → <see cref="LiquidityClass.Tradable"/>;
/// if the tokenized value is unknown, the ratio is not checked.</item>
/// <item>Otherwise → <see cref="LiquidityClass.Thin"/>.</item>
/// </list>
/// Thresholds are inclusive (a value equal to a threshold passes it).
/// </remarks>
public static class LiquidityClassifier
{
    public static LiquidityAssessment Classify(
        double? liquidityUsd,
        double? volume24hUsd,
        double? solanaValueUsd,
        LiquidityThresholds? thresholds = null)
    {
        LiquidityThresholds t = thresholds ?? LiquidityThresholds.Default;

        // A nullable double can still hold a negative or NaN value: both mean "no usable data".
        if (liquidityUsd == null || liquidityUsd.Value < 0 || double.IsNaN(liquidityUsd.Value))
        {
            return new LiquidityAssessment(LiquidityClass.NoData, null, LiquidityReason.NoPool);
        }

        double liquidity = liquidityUsd.Value;

        double? ratio = null;
        if (solanaValueUsd != null && solanaValueUsd.Value > 0)
        {
            ratio = liquidity / solanaValueUsd.Value;
        }

        double volume = volume24hUsd ?? 0;
        if (volume < t.MinVolume24hUsd)
        {
            return new LiquidityAssessment(LiquidityClass.Illiquid, ratio, LiquidityReason.LowVolume);
        }

        if (liquidity < t.ThinMinLiquidityUsd)
        {
            return new LiquidityAssessment(LiquidityClass.Illiquid, ratio, LiquidityReason.LowLiquidity);
        }

        if (liquidity < t.TradableMinLiquidityUsd)
        {
            return new LiquidityAssessment(LiquidityClass.Thin, ratio, LiquidityReason.ModerateLiquidity);
        }

        if (ratio == null)
        {
            return new LiquidityAssessment(LiquidityClass.Tradable, null, LiquidityReason.TradableRatioUnknown);
        }

        if (ratio.Value >= t.TradableMinRatio)
        {
            return new LiquidityAssessment(LiquidityClass.Tradable, ratio, LiquidityReason.Tradable);
        }

        return new LiquidityAssessment(LiquidityClass.Thin, ratio, LiquidityReason.LowRatio);
    }
}
