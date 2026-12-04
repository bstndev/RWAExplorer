namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>
/// A notable fact about the market, ready to print in the daily report.
/// The report is frozen as JSON: <see cref="Values"/> and <see cref="Labels"/> keep every number and name the
/// sentence uses, so it can be rendered again (other wording, an image) without reading the database.
/// </summary>
/// <param name="RuleId">Stable id of the rule that produced it (see <see cref="InsightRuleIds"/>).</param>
/// <param name="Headline">English sentence; numbers formatted with the invariant culture.</param>
/// <param name="Values">Numbers used by the sentence, by name (USD amounts unrounded, percentages in percent).</param>
/// <param name="Labels">Names used by the sentence (token symbols, mints, RWA names), by name.</param>
public sealed record Insight(
    string RuleId,
    string Headline,
    IReadOnlyDictionary<string, double> Values,
    IReadOnlyDictionary<string, string> Labels);

/// <summary>Stable ids of the insight rules. Stored in frozen reports: never rename one.</summary>
public static class InsightRuleIds
{
    public const string MarketTotals = "market-totals-7d";
    public const string NewTokens = "new-tokens-7d";
    public const string TopMovers = "top-movers-24h";
    public const string HighValueIlliquid = "high-value-illiquid";
    public const string VersionPriceGap = "version-price-gap";
}

/// <summary>Builds the value and label maps of an <see cref="Insight"/> in a fixed (ordinal) key order.</summary>
internal sealed class InsightData
{
    public SortedDictionary<string, double> Values { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
    public SortedDictionary<string, string> Labels { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Adds a number; a null value is left out (missing, not 0).</summary>
    public void Add(string key, double? value)
    {
        if (value != null)
        {
            Values[key] = value.Value;
        }
    }

    public void Label(string key, string? value)
    {
        if (value != null)
        {
            Labels[key] = value;
        }
    }

    public Insight ToInsight(string ruleId, string headline)
    {
        return new Insight(ruleId, headline, Values, Labels);
    }
}
