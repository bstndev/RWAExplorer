namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// Runs the insight rules of the daily report in a fixed order and keeps only the notable insights.
/// Pure: same states and options, same insights.
/// </summary>
public sealed class InsightEngine
{
    private readonly List<IInsightRule> _rules;

    /// <param name="rules">Rules, in the order their insights appear in the report.</param>
    public InsightEngine(IEnumerable<IInsightRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules.ToList();
    }

    /// <summary>The rules of the report, in report order.</summary>
    public static InsightEngine CreateDefault(InsightOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new InsightEngine(new IInsightRule[]
        {
            new MarketTotalsRule(options),
            new NewTokensRule(options),
            new TopMoversRule(options),
            new HighValueIlliquidRule(options),
            new VersionPriceGapRule(options),
        });
    }

    public IReadOnlyList<IInsightRule> Rules
    {
        get { return _rules; }
    }

    /// <summary>The notable insights, in rule order.</summary>
    /// <param name="weekAgo">Market about 7 days earlier, or null when unknown (rules that need it stay silent).</param>
    public IReadOnlyList<Insight> Run(MarketState now, MarketState? weekAgo)
    {
        ArgumentNullException.ThrowIfNull(now);
        var insights = new List<Insight>();
        foreach (IInsightRule rule in _rules)
        {
            Insight? insight = rule.Evaluate(now, weekAgo);
            if (insight != null)
            {
                insights.Add(insight);
            }
        }

        return insights;
    }
}
