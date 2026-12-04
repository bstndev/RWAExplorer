using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Analytics.Insights;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>Reads the market state at a given time from the stored snapshots, for the report insights. Never calls the API.</summary>
public sealed class MarketStateReader
{
    private readonly AppDbContext _db;

    public MarketStateReader(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// The market as it was at <paramref name="atUtc"/>: for each Solana token, its latest snapshot at or before that
    /// time, provided it is no older than <paramref name="tolerance"/>. A token without such a snapshot is left out
    /// (its state at that time is unknown). Returns null when no token has one, so a rule comparing with
    /// "a week ago" stays silent instead of comparing with a wrong date.
    /// The state's time is that of its most recent snapshot.
    /// </summary>
    public async Task<MarketState?> StateAtAsync(DateTime atUtc, TimeSpan tolerance, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(tolerance, TimeSpan.Zero);
        DateTime at = atUtc;
        if (at.Kind == DateTimeKind.Local)
        {
            at = at.ToUniversalTime();
        }

        List<TokenStateRow> rows = await TokenStateQuery.ReadAsync(_db, at, at - tolerance, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return null;
        }

        DateTime asOf = rows.Max(r => r.SnapshotAtUtc);
        return new MarketState(asOf, rows);
    }
}
