using RwaExplorer.Core.Analytics.Insights;

namespace RwaExplorer.Web.Pulse;

/// <summary>
/// The daily read of the market: its state at 00:00 UTC on <see cref="Day"/>, compared with 7 days earlier, and the
/// notable facts found by the insight rules. Built from stored snapshots only, so the same day always gives the
/// same read (as long as its snapshots are kept).
/// </summary>
/// <param name="Day">UTC day of the read; the market is taken at the start of that day.</param>
/// <param name="Now">Market at 00:00 UTC on <paramref name="Day"/>.</param>
/// <param name="WeekAgo">Market 7 days earlier, or null when no snapshot is close enough (7-day rules stay silent).</param>
/// <param name="Insights">Notable facts, in rule order.</param>
public sealed record PulseDay(DateOnly Day, MarketState Now, MarketState? WeekAgo, IReadOnlyList<Insight> Insights)
{
    /// <summary>Verified tokenized value of the Solana market.</summary>
    public double ValueUsd
    {
        get { return Now.Summary.Totals.ValueUsd; }
    }

    /// <summary>Change of the verified value over 7 days, in percent; null when either side has no verified total.</summary>
    public double? ValueChangePct
    {
        get
        {
            if (WeekAgo == null)
            {
                return null;
            }

            double before = WeekAgo.Summary.Totals.ValueUsd;
            double now = Now.Summary.Totals.ValueUsd;
            if (before <= 0 || now <= 0 || double.IsNaN(before) || double.IsNaN(now))
            {
                return null;
            }

            return (now - before) / before * 100;
        }
    }

    /// <summary>"Solana RWA Pulse, 5 Dec 2026".</summary>
    public string Title
    {
        get { return "Solana RWA Pulse, " + PulseLinks.DisplayDate(Day); }
    }
}
