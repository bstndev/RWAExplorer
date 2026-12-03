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

        var output = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temp = output + ".tmp";
        File.Delete(temp);

        // 1. Consistent copy of the live database.
        var connection = source.Database.GetDbConnection();
        await source.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await ExecuteAsync(connection, $"VACUUM INTO '{temp.Replace("'", "''", StringComparison.Ordinal)}';", ct).ConfigureAwait(false);
        }
        finally
        {
            await source.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        // 2. Thin and clean the copy.
        int kept, removed;
        DateTime? latest;
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={temp};Pooling=False").Options;
        await using (var copy = new AppDbContext(options))
        {
            var keys = await copy.TokenSnapshots.AsNoTracking()
                .Select(s => new { s.TokenId, s.AtUtc })
                .ToListAsync(ct).ConfigureAwait(false);
            latest = keys.Count == 0 ? null : keys.Max(k => k.AtUtc);

            var toRemove = latest is null
                ? new List<(int TokenId, DateTime AtUtc)>()
                : SnapshotsToRemove(keys.Select(k => (k.TokenId, k.AtUtc)), latest.Value);
            foreach (var chunk in toRemove.Chunk(5_000))
            {
                copy.TokenSnapshots.RemoveRange(chunk.Select(k => new TokenSnapshot { TokenId = k.TokenId, AtUtc = k.AtUtc }));
                await copy.SaveChangesAsync(ct).ConfigureAwait(false);
                copy.ChangeTracker.Clear();
            }

            removed = toRemove.Count;
            kept = keys.Count - removed;

            await copy.SyncStates.ExecuteDeleteAsync(ct).ConfigureAwait(false);

            var copyConnection = copy.Database.GetDbConnection();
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
        var size = new FileInfo(output).Length;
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
        foreach (var (tokenId, at) in snapshots.OrderBy(s => s.AtUtc))
        {
            var age = latestUtc - at;
            if (age <= FullResolution)
            {
                continue;
            }

            var bucket = age <= HourlyResolution
                ? new DateTime(at.Year, at.Month, at.Day, at.Hour, 0, 0, DateTimeKind.Utc)
                : new DateTime(at.Year, at.Month, at.Day, 0, 0, 0, DateTimeKind.Utc);
            if (!seenBuckets.Add((tokenId, bucket)))
            {
                remove.Add((tokenId, at));
            }
        }

        return remove;
    }

    private static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Internal SQL only (VACUUM INTO / PRAGMA cannot be parameterized).
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
