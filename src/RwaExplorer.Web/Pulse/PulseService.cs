using Microsoft.Extensions.Caching.Memory;
using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Web.Pulse;

/// <summary>
/// Builds the daily read (<see cref="PulseDay"/>) on demand from the stored snapshots. Nothing is scheduled and
/// nothing is stored: the read of a day only depends on the snapshots taken before its midnight, so computing it
/// again gives the same result. Reads the database only, never the API; results are kept in memory for a while.
/// </summary>
public sealed class PulseService
{
    /// <summary>A token's snapshot counts for a time when it is at most this much older (the market syncs every hour).</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromHours(6);

    /// <summary>How long a read stays in memory.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

    private static readonly InsightEngine Engine = InsightEngine.CreateDefault(InsightOptions.Default);

    private readonly MarketStateReader _states;
    private readonly IMemoryCache _cache;

    public PulseService(MarketStateReader states, IMemoryCache cache)
    {
        _states = states;
        _cache = cache;
    }

    /// <summary>The read of <paramref name="day"/>; null when no snapshot is close enough to its midnight.</summary>
    public async Task<PulseDay?> ForDayAsync(DateOnly day, CancellationToken ct = default)
    {
        string key = "pulse:" + PulseLinks.Iso(day);
        CachedPulse? cached;
        if (_cache.TryGetValue(key, out cached) && cached != null)
        {
            return cached.Pulse;
        }

        PulseDay? pulse = await BuildAsync(day, ct).ConfigureAwait(false);
        _cache.Set(key, new CachedPulse(pulse), CacheDuration);
        return pulse;
    }

    /// <summary>Most days the dashboard steps back to find a day with a read.</summary>
    public const int MaxDaysBack = 7;

    /// <summary>
    /// The read the dashboard shows: that of the day of the latest snapshot, or, when no snapshot is close enough
    /// to that day's midnight (syncs stopped or irregular), of the most recent earlier day that has one, up to
    /// <see cref="MaxDaysBack"/> days back. Null when none has.
    /// </summary>
    public async Task<PulseDay?> LatestAsync(DateTime latestSnapshotUtc, CancellationToken ct = default)
    {
        DateOnly day = LatestDay(latestSnapshotUtc);
        for (int back = 0; back <= MaxDaysBack; back++)
        {
            PulseDay? pulse = await ForDayAsync(day.AddDays(-back), ct).ConfigureAwait(false);
            if (pulse != null)
            {
                return pulse;
            }
        }

        return null;
    }

    /// <summary>00:00 UTC on <paramref name="day"/>.</summary>
    public static DateTime StartUtc(DateOnly day)
    {
        return day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    }

    /// <summary>
    /// The day the dashboard reads: the UTC day of the most recent snapshot. With live data that is today; with a
    /// database whose sync stopped, it is the last day that has data, so the read never comes out empty.
    /// </summary>
    public static DateOnly LatestDay(DateTime latestSnapshotUtc)
    {
        return DateOnly.FromDateTime(latestSnapshotUtc);
    }

    private async Task<PulseDay?> BuildAsync(DateOnly day, CancellationToken ct)
    {
        DateTime start = StartUtc(day);
        MarketState? now = await _states.StateAtAsync(start, Tolerance, ct).ConfigureAwait(false);
        if (now == null)
        {
            return null;
        }

        MarketState? weekAgo = await _states.StateAtAsync(start.AddDays(-7), Tolerance, ct).ConfigureAwait(false);
        IReadOnlyList<Insight> insights = Engine.Run(now, weekAgo);
        return new PulseDay(day, now, weekAgo, insights);
    }

    /// <summary>Cache entry, so that "no read for this day" is cached too.</summary>
    private sealed record CachedPulse(PulseDay? Pulse);
}
