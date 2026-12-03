using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace RwaExplorer.Infrastructure.Persistence;

/// <param name="SeedCopied">The shipped pre-filled database was copied because no database existed.</param>
/// <param name="BackupPath">Backup taken before migrating (or before replacing a legacy database), if any.</param>
/// <param name="AppliedMigrations">Migrations applied by this initialization.</param>
public sealed record DatabaseInitResult(bool SeedCopied, string? BackupPath, IReadOnlyList<string> AppliedMigrations);

/// <summary>
/// Prepares the SQLite database at startup:
/// <list type="number">
/// <item>no database file yet and a seed exists → copy the seed (the seed itself is never written to);</item>
/// <item>pending EF Core migrations → back up with <c>VACUUM INTO</c>, then migrate (data is kept);</item>
/// <item>legacy database created before migrations existed (no history table) → back up, then recreate;</item>
/// <item>enable WAL mode.</item>
/// </list>
/// </summary>
public static class DatabaseInitializer
{
    public const string DefaultSeedPath = "seed/rwaexplorer.seed.db";

    public static async Task<DatabaseInitResult> InitializeAsync(
        AppDbContext db, string? seedPath = null, ILogger? logger = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        string? databaseFile = DatabaseFile(db.Database.GetConnectionString());
        bool seedCopied = false;
        if (databaseFile != null)
        {
            seedCopied = CopySeedIfMissing(databaseFile, seedPath, logger);
        }

        DbConnection connection = db.Database.GetDbConnection();
        string? backup = null;
        bool legacy;
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            int tables = await CountAsync(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';", ct).ConfigureAwait(false);
            int historyTables = await CountAsync(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory';", ct).ConfigureAwait(false);
            bool hasHistory = historyTables > 0;
            legacy = tables > 0 && !hasHistory;

            List<string> pending = new List<string>();
            if (!legacy)
            {
                IEnumerable<string> pendingMigrations = await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false);
                pending = pendingMigrations.ToList();
            }

            if (databaseFile != null && tables > 0 && (legacy || pending.Count > 0))
            {
                // VACUUM INTO writes a complete, consistent copy (including pages still in the WAL file).
                string label = legacy ? "legacy" : "pre-" + pending[0];
                backup = BackupPath(databaseFile, label);
                string escapedBackup = backup.Replace("'", "''", StringComparison.Ordinal);
                await ExecuteAsync(connection, $"VACUUM INTO '{escapedBackup}';", ct).ConfigureAwait(false);

                string action = legacy ? "replacing a pre-migrations database" : $"applying {pending.Count} migration(s)";
                logger?.LogWarning("Database backed up to {Backup} before {Action}.", backup, action);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        if (legacy)
        {
            // Created by EnsureCreated before migrations existed: cannot be migrated in place.
            // The file must not be held open (Windows refuses to delete it): release pooled connections first.
            SqliteConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(ct).ConfigureAwait(false);
        }

        IEnumerable<string> appliedBefore = await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false);
        HashSet<string> before = appliedBefore.ToHashSet(StringComparer.Ordinal);
        await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        IEnumerable<string> appliedAfter = await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false);
        List<string> applied = appliedAfter.Where(m => !before.Contains(m)).ToList();
        if (applied.Count > 0)
        {
            logger?.LogInformation("Applied migrations: {Migrations}", string.Join(", ", applied));
        }

        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            // WAL: readers (web pages) never block the single writer (sync jobs), and vice versa.
            await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;", ct).ConfigureAwait(false);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return new DatabaseInitResult(seedCopied, backup, applied);
    }

    /// <summary>Full path of the SQLite file, or null for an in-memory database.</summary>
    public static string? DatabaseFile(string? connectionString)
    {
        if (connectionString == null)
        {
            return null;
        }

        string dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrEmpty(dataSource) || dataSource == ":memory:")
        {
            return null;
        }

        return Path.GetFullPath(dataSource);
    }

    private static bool CopySeedIfMissing(string databaseFile, string? seedPath, ILogger? logger)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databaseFile)!);
        if (File.Exists(databaseFile) || string.IsNullOrWhiteSpace(seedPath))
        {
            return false;
        }

        string seed = Path.GetFullPath(seedPath);
        if (!File.Exists(seed))
        {
            return false;
        }

        // Stale WAL side files from a deleted database would corrupt the copied one.
        File.Delete(databaseFile + "-wal");
        File.Delete(databaseFile + "-shm");
        File.Copy(seed, databaseFile);
        logger?.LogInformation("No database found: copied the shipped pre-filled database from {Seed}.", seed);
        return true;
    }

    /// <summary>e.g. data/rwaexplorer.pre-20261203175623_InitialCreate-20261204T081500Z.bak.db</summary>
    private static string BackupPath(string databaseFile, string label)
    {
        string directory = Path.GetDirectoryName(databaseFile)!;
        string name = Path.GetFileNameWithoutExtension(databaseFile);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return Path.Combine(directory, $"{name}.{label}-{stamp}.bak.db");
    }

    private static async Task<int> CountAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        object? result = await ExecuteAsync(connection, sql, ct).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private static async Task<object?> ExecuteAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using DbCommand command = connection.CreateCommand();
#pragma warning disable CA2100 // Internal SQL only (PRAGMA / VACUUM INTO cannot be parameterized).
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }
}
