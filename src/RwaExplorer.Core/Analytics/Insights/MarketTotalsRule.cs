using System.Globalization;

namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// Total verified value and total DEX liquidity of the Solana RWA market, with their change over 7 days.
/// Needs the week-ago state: without it there is no change to report, and the totals alone are shown elsewhere.
/// Notable when the value or the liquidity moved by at least <see cref="InsightOptions.TotalsMinChangePct"/>
/// (set it to 0 to always print the totals). A change is unknown, never 0, when either side has no verified total.
/// </summary>
public sealed class MarketTotalsRule : IInsightRule
{
    private readonly InsightOptions _options;

    public MarketTotalsRule(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public string Id
    {
        get { return InsightRuleIds.MarketTotals; }
    }

    public Insight? Evaluate(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);
        if (weekAgo == null)
        {
            return null;
        }

        MarketAggregate current = now.Summary.Totals;
        MarketAggregate before = weekAgo.Summary.Totals;
        double? valueChange = ChangePct(current.ValueUsd, before.ValueUsd);
        double? liquidityChange = ChangePct(current.LiquidityUsd, before.LiquidityUsd);
        if (!IsNotable(valueChange) && !IsNotable(liquidityChange))
        {
            return null;
        }

        var parts = new List<string>();
        var data = new InsightData();
        if (current.ValueUsd > 0)
        {
            parts.Add(Part("Verified tokenized value on Solana", current.ValueUsd, valueChange));
            data.Add("value_usd", current.ValueUsd);
            data.Add("value_usd_7d_ago", Numbers.Positive(before.ValueUsd));
            data.Add("value_change_pct", valueChange);
        }

        if (current.LiquidityUsd > 0)
        {
            parts.Add(Part("DEX liquidity", current.LiquidityUsd, liquidityChange));
            data.Add("liquidity_usd", current.LiquidityUsd);
            data.Add("liquidity_usd_7d_ago", Numbers.Positive(before.LiquidityUsd));
            data.Add("liquidity_change_pct", liquidityChange);
        }

        data.Label("compared_to_utc", weekAgo.AtUtc.ToString("o", CultureInfo.InvariantCulture));
        return data.ToInsight(Id, string.Join(" ", parts));
    }

    private bool IsNotable(double? changePct)
    {
        return changePct != null && Math.Abs(changePct.Value) >= _options.TotalsMinChangePct;
    }

    /// <summary>Change in percent; null when either side is 0 or unusable (no verified total to compare).</summary>
    private static double? ChangePct(double now, double before)
    {
        double? current = Numbers.Positive(now);
        double? previous = Numbers.Positive(before);
        if (current == null || previous == null)
        {
            return null;
        }

        return (current.Value - previous.Value) / previous.Value * 100;
    }

    private static string Part(string label, double usd, double? changePct)
    {
        if (changePct == null)
        {
            return label + ": " + InsightFormat.Money(usd) + ".";
        }

        return label + ": " + InsightFormat.Money(usd) + " (" + InsightFormat.SignedPercent(changePct.Value) + " over 7 days).";
    }
}
