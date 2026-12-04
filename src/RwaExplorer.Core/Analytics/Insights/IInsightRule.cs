namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>A rule that looks for one kind of notable fact in the market.</summary>
public interface IInsightRule
{
    /// <summary>Stable id, also written in the produced <see cref="Insight"/>.</summary>
    string Id { get; }

    /// <summary>
    /// The insight, or null when there is nothing notable or when the data it needs is missing.
    /// A rule never guesses: it stays silent rather than compare with a wrong or incomplete state.
    /// </summary>
    /// <param name="now">Current market.</param>
    /// <param name="weekAgo">Market about 7 days earlier; null when the database has no state close enough to that date.</param>
    Insight? Evaluate(MarketState now, MarketState? weekAgo);
}
