using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <param name="Path">Exported file.</param>
/// <param name="SizeBytes">File size after VACUUM.</param>
/// <param name="SnapshotsKept">Snapshots left after thinning.</param>
/// <param name="SnapshotsRemoved">Snapshots removed by thinning.</param>
/// <param name="DataAsOfUtc">Time of the latest snapshot (shown as "Data as of …").</param>
public sealed record SeedExportResult(string Path, long SizeBytes, int SnapshotsKept, int SnapshotsRemoved, DateTime? DataAsOfUtc);

/// <summary>
/// Produces the pre-filled database shipped with the app (<c>seed export</c> command):
/// consistent copy (VACUUM INTO) → thinning of snapshots → empty sync journal (so jobs are due if sync is turned on)
/// → single self-contained file (rollback journal, VACUUM). The source database is never modified.
/// </summary>
public static class SeedExporter
{
    /// <summary>Snapshots kept at full resolution (15 min) before the latest one.</summary>
    public static readonly TimeSpan FullResolution = TimeSpan.FromHours(48);

    /// <summary>Beyond <see cref="FullResolution"/> and up to this age: one snapshot per token per hour; older: one per day.</summary>
    public static readonly TimeSpan HourlyResolution = TimeSpan.FromDays(7);

    public static async Task<SeedExportResult> ExportAsync(AppDbContext source, string outputPath, ILogger? logger = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        string output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string temp = output + ".tmp";
        File.Delete(temp);

        // 1. Consistent copy of the live database.
        DbConnection connection = source.Database.GetDbConnection();
        await source.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            string escapedTemp = temp.Replace("'", "''", StringComparison.Ordinal);
            await ExecuteAsync(connection, $"VACUUM INTO '{escapedTemp}';", ct).ConfigureAwait(false);
        }
        finally
        {
            await source.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        // 2. Thin and clean the copy.
        int kept;
        int removed;
        DateTime? latest = null;
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={temp};Pooling=False")
            .Options;
        await using (var copy = new AppDbContext(options))
        {
            // Anonymous type: "var" is required here.
            var keys = await copy.TokenSnapshots.AsNoTracking()
                .Select(s => new { s.TokenId, s.AtUtc })
                .ToListAsync(ct).ConfigureAwait(false);
            if (keys.Count > 0)
            {
                latest = keys.Max(k => k.AtUtc);
            }

            var toRemove = new List<(int TokenId, DateTime AtUtc)>();
            if (latest != null)
            {
                toRemove = SnapshotsToRemove(keys.Select(k => (k.TokenId, k.AtUtc)), latest.Value);
            }

            foreach ((int TokenId, DateTime AtUtc)[] chunk in toRemove.Chunk(5_000))
            {
                copy.TokenSnapshots.RemoveRange(chunk.Select(k => new TokenSnapshot { TokenId = k.TokenId, AtUtc = k.AtUtc }));
                await copy.SaveChangesAsync(ct).ConfigureAwait(false);
                copy.ChangeTracker.Clear();
            }

            removed = toRemove.Count;
            kept = keys.Count - removed;

            await copy.SyncStates.ExecuteDeleteAsync(ct).ConfigureAwait(false);

            DbConnection copyConnection = copy.Database.GetDbConnection();
            await copy.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
            try
            {
                await ExecuteAsync(copyConnection, "PRAGMA journal_mode=DELETE;", ct).ConfigureAwait(false);
                await ExecuteAsync(copyConnection, "VACUUM;", ct).ConfigureAwait(false);
            }
            finally
            {
                await copy.Database.CloseConnectionAsync().ConfigureAwait(false);
            }
        }

        // 3. Replace the output file.
        SqliteConnection.ClearAllPools();
        File.Move(temp, output, overwrite: true);
        long size = new FileInfo(output).Length;
        logger?.LogInformation("Seed exported to {Path}: {Size} KB, {Kept} snapshots kept, {Removed} removed, data as of {AsOf:u}.",
            output, size / 1024, kept, removed, latest);
        return new SeedExportResult(output, size, kept, removed, latest);
    }

    /// <summary>
    /// Thinning rule, relative to the latest snapshot: keep everything within <see cref="FullResolution"/>;
    /// up to <see cref="HourlyResolution"/>, keep the first snapshot of each hour per token; older, the first of each day.
    /// </summary>
    public static List<(int TokenId, DateTime AtUtc)> SnapshotsToRemove(IEnumerable<(int TokenId, DateTime AtUtc)> snapshots, DateTime latestUtc)
    {
        var remove = new List<(int, DateTime)>();
        var seenBuckets = new HashSet<(int, DateTime)>();
        foreach ((int tokenId, DateTime at) in snapshots.OrderBy(s => s.AtUtc))
        {
            TimeSpan age = latestUtc - at;
            if (age <= FullResolution)
            {
                continue;
            }

            // One snapshot per token per bucket: the hour when recent enough, otherwise the day.
            DateTime bucket;
            if (age <= HourlyResolution)
            {
                bucket = new DateTime(at.Year, at.Month, at.Day, at.Hour, 0, 0, DateTimeKind.Utc);
            }
            else
            {
                bucket = new DateTime(at.Year, at.Month, at.Day, 0, 0, 0, DateTimeKind.Utc);
            }

            if (!seenBuckets.Add((tokenId, bucket)))
            {
                remove.Add((tokenId, at));
            }
        }

        return remove;
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using DbCommand command = connection.CreateCommand();
#pragma warning disable CA2100 // Internal SQL only (VACUUM INTO / PRAGMA cannot be parameterized).
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
