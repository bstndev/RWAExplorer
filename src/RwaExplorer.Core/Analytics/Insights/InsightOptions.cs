namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>Thresholds of the insight rules: a rule speaks only when its fact crosses them.</summary>
public sealed record InsightOptions
{
    public static InsightOptions Default { get; } = new InsightOptions();

    /// <summary>
    /// Market totals: smallest 7-day change, in percent, of the verified value or of the DEX liquidity that makes
    /// the totals sentence notable. Default 5 %. Set 0 to always print the totals when a week-ago state exists.
    /// </summary>
    public double TotalsMinChangePct { get; init; } = 5;

    /// <summary>New tokens: a token is new when the catalog first saw it within this window. Default 7 days.</summary>
    public TimeSpan NewTokensWindow { get; init; } = TimeSpan.FromDays(7);

    /// <summary>New tokens: smallest number of new tokens worth a sentence. Default 1.</summary>
    public int NewTokensMinCount { get; init; } = 1;

    /// <summary>Most token names listed in one sentence; the rest is summed up as "and N more". Default 3.</summary>
    public int MaxListedTokens { get; init; } = 3;

    /// <summary>
    /// Top movers: only tokens with at least this DEX liquidity on Solana compete, so a nearly empty pool cannot
    /// be the top mover. Default $50,000 (the liquidity floor of the Tradable class).
    /// </summary>
    public double MoverMinLiquidityUsd { get; init; } = 50_000;

    /// <summary>Top movers: smallest absolute 24-hour price change, in percent, worth a mention. Default 2 %.</summary>
    public double MoverMinChangePct { get; init; } = 2;

    /// <summary>High value but illiquid: smallest verified Solana value of a token to count it. Default $1M.</summary>
    public double IlliquidMinValueUsd { get; init; } = 1_000_000;

    /// <summary>High value but illiquid: smallest number of such tokens worth a sentence. Default 1.</summary>
    public int IlliquidMinCount { get; init; } = 1;

    /// <summary>
    /// Price gap between versions: both tokens need at least this DEX liquidity, otherwise their onchain price is
    /// not reliable. Default $50,000.
    /// </summary>
    public double PriceGapMinLiquidityUsd { get; init; } = 50_000;

    /// <summary>Price gap between versions: smallest gap, in percent, worth a sentence. Default 1 %.</summary>
    public double PriceGapMinPct { get; init; } = 1;

    /// <summary>
    /// Price gap between versions: larger gaps are ignored. Such a gap usually means the two tokens do not stand for
    /// the same quantity of the asset (different share ratio), not a trading opportunity. Default 50 %.
    /// </summary>
    public double PriceGapMaxPct { get; init; } = 50;
}
