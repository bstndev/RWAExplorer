using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace RwaExplorer.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Bump whenever the EF model changes. The database is a cache rebuildable from the API (no migrations):
    /// on a version mismatch it is dropped and recreated, then the sync jobs refill it.
    /// </summary>
    public const int SchemaVersion = 2;

    /// <summary>Creates the SQLite file (and its folder) if needed, the schema, and enables WAL mode.</summary>
    public static async Task InitializeAsync(AppDbContext db, ILogger? logger = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        EnsureDirectoryExists(db.Database.GetConnectionString());

        var connection = db.Database.GetDbConnection();
        int version, tables;
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            version = Convert.ToInt32(await ScalarAsync(connection, "PRAGMA user_version;", ct).ConfigureAwait(false));
            tables = Convert.ToInt32(await ScalarAsync(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table';", ct).ConfigureAwait(false));
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }

        if (tables > 0 && version != SchemaVersion)
        {
            logger?.LogWarning("Database schema version {Old} != {New}: recreating the cache database.", version, SchemaVersion);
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
    }

    private static void EnsureDirectoryExists(string? connectionString)
    {
        if (connectionString is null)
        {
            return;
        }

        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrEmpty(dataSource) || dataSource == ":memory:")
        {
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static async Task<object?> ScalarAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Constant SQL only (PRAGMA cannot be parameterized).
        command.CommandText = sql;
#pragma warning restore CA2100
        return await command.ExecuteScalarAsync(ct).ConfigureAwait(false);
    }
}
