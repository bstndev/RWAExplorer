using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Web.Formatting;

/// <summary>Labels, CSS classes and sentences of the liquidity classes. Thresholds come from <see cref="LiquidityThresholds"/>.</summary>
public static class LiquidityText
{
    public static string Label(LiquidityClass liquidityClass)
    {
        switch (liquidityClass)
        {
            case LiquidityClass.Tradable:
                return "Tradable";
            case LiquidityClass.Thin:
                return "Thin";
            case LiquidityClass.Illiquid:
                return "Illiquid";
            default:
                return "No data";
        }
    }

    /// <summary>
    /// CSS modifier key of the class: "tradable", "thin", "illiquid", "nodata" (chip--tradable, classbar__seg--thin…).
    /// The colours come from the --color-class-* tokens.
    /// </summary>
    public static string CssClass(LiquidityClass liquidityClass)
    {
        switch (liquidityClass)
        {
            case LiquidityClass.Tradable:
                return "tradable";
            case LiquidityClass.Thin:
                return "thin";
            case LiquidityClass.Illiquid:
                return "illiquid";
            default:
                return "nodata";
        }
    }

    /// <summary>What the class means in general (legend, tooltip when the reason is not known).</summary>
    public static string Definition(LiquidityClass liquidityClass)
    {
        LiquidityThresholds t = LiquidityThresholds.Default;
        switch (liquidityClass)
        {
            case LiquidityClass.Tradable:
                return $"At least {DisplayFormat.UsdRound(t.TradableMinLiquidityUsd)} of DEX liquidity on Solana, "
                    + $"and at least {DisplayFormat.Ratio(t.TradableMinRatio)} of the tokenized value.";
            case LiquidityClass.Thin:
                return $"At least {DisplayFormat.UsdRound(t.ThinMinLiquidityUsd)} of DEX liquidity on Solana, "
                    + "but not enough to be Tradable.";
            case LiquidityClass.Illiquid:
                return $"Less than {DisplayFormat.UsdRound(t.ThinMinLiquidityUsd)} of DEX liquidity on Solana, "
                    + $"or less than {DisplayFormat.UsdRound(t.MinVolume24hUsd)} traded in 24 h.";
            default:
                return "No DEX pool known for this token on Solana.";
        }
    }

    /// <summary>Whether the token page offers a Jupiter swap link: not when no DEX pool is known, as there is no route to take.</summary>
    public static bool ShowTradeLink(LiquidityClass liquidityClass)
    {
        return liquidityClass != LiquidityClass.NoData;
    }

    /// <summary>Why one token got its class, as a sentence.</summary>
    public static string Describe(LiquidityReason reason)
    {
        LiquidityThresholds t = LiquidityThresholds.Default;
        switch (reason)
        {
            case LiquidityReason.NoPool:
                return "No DEX pool known for this token on Solana.";
            case LiquidityReason.LowVolume:
                return $"Less than {DisplayFormat.UsdRound(t.MinVolume24hUsd)} traded on Solana DEXs in the last 24 h.";
            case LiquidityReason.LowLiquidity:
                return $"Less than {DisplayFormat.UsdRound(t.ThinMinLiquidityUsd)} of DEX liquidity on Solana.";
            case LiquidityReason.ModerateLiquidity:
                return $"Between {DisplayFormat.UsdRound(t.ThinMinLiquidityUsd)} and "
                    + $"{DisplayFormat.UsdRound(t.TradableMinLiquidityUsd)} of DEX liquidity on Solana.";
            case LiquidityReason.LowRatio:
                return $"At least {DisplayFormat.UsdRound(t.TradableMinLiquidityUsd)} of DEX liquidity, "
                    + $"but less than {DisplayFormat.Ratio(t.TradableMinRatio)} of the tokenized value.";
            case LiquidityReason.Tradable:
                return $"At least {DisplayFormat.UsdRound(t.TradableMinLiquidityUsd)} of DEX liquidity, "
                    + $"and at least {DisplayFormat.Ratio(t.TradableMinRatio)} of the tokenized value.";
            case LiquidityReason.TradableRatioUnknown:
                return $"At least {DisplayFormat.UsdRound(t.TradableMinLiquidityUsd)} of DEX liquidity; "
                    + "the tokenized value is unknown, so the ratio could not be checked.";
            default:
                return "";
        }
    }
}
