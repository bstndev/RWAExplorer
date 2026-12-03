using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace RwaExplorer.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Bump whenever the EF model changes. During development there are no migrations: on a version mismatch
    /// the database is <b>backed up</b> next to itself, then dropped and recreated, and the sync jobs refill it.
    /// (Before the production deployment this is replaced by EF Core migrations — plan T4.0.)
    /// </summary>
    public const int SchemaVersion = 2;

    /// <summary>Creates the SQLite file (and its folder) if needed, the schema, and enables WAL mode.</summary>
    /// <returns>Path of the backup taken before a recreation, or null when none was needed.</returns>
    public static async Task<string?> InitializeAsync(AppDbContext db, ILogger? logger = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var databaseFile = DatabaseFile(db.Database.GetConnectionString());
        if (databaseFile is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(databaseFile)!);
        }

        var connection = db.Database.GetDbConnection();
        string? backup = null;
        bool recreate;
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            var version = Convert.ToInt32(await ScalarAsync(connection, "PRAGMA user_version;", ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            var tables = Convert.ToInt32(await ScalarAsync(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table';", ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            recreate = tables > 0 && version != SchemaVersion;

            if (recreate && databaseFile is not null)
            {
                // VACUUM INTO writes a complete, consistent copy (including pages still in the WAL file).
                backup = BackupPath(databaseFile, version);
                await ScalarAsync(connection, $"VACUUM INTO '{backup.Replace("'", "''", StringComparison.Ordinal)}';", ct).ConfigureAwait(false);
                logger?.LogWarning("Database schema version {Old} != {New}: backed up to {Backup}, recreating the database.",
                    version, SchemaVersion, backup);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        if (recreate)
        {
            // The file must not be held open (Windows refuses to delete it): release pooled connections first.
            SqliteConnection.ClearAllPools();
            await db.Database.EnsureDeletedAsync(ct).ConfigureAwait(false);
        }

        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            await db.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);
            await ScalarAsync(connection, $"PRAGMA user_version = {SchemaVersion};", ct).ConfigureAwait(false);

            // WAL: readers (web pages) never block the single writer (sync jobs), and vice versa.
            await ScalarAsync(connection, "PRAGMA journal_mode=WAL;", ct).ConfigureAwait(false);
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        return backup;
    }

    /// <summary>Full path of the SQLite file, or null for an in-memory database.</summary>
    private static string? DatabaseFile(string? connectionString)
    {
        if (connectionString is null)
        {
            return null;
        }

        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        return string.IsNullOrEmpty(dataSource) || dataSource == ":memory:" ? null : Path.GetFullPath(dataSource);
    }

    /// <summary>e.g. data/rwaexplorer.v1-20261204T081500Z.bak.db</summary>
    private static string BackupPath(string databaseFile, int oldVersion)
    {
        var directory = Path.GetDirectoryName(databaseFile)!;
        var name = Path.GetFileNameWithoutExtension(databaseFile);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return Path.Combine(directory, $"{name}.v{oldVersion}-{stamp}.bak.db");
    }

    private static async Task<object?> ScalarAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Internal SQL only (PRAGMA / VACUUM INTO cannot be parameterized).
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }
}
