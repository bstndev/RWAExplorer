using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace RwaExplorer.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>Creates the SQLite file (and its folder) if needed, the schema, and enables WAL mode.</summary>
    public static async Task InitializeAsync(AppDbContext db, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        var connectionString = db.Database.GetConnectionString();
        if (connectionString is not null)
        {
            var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
            if (!string.IsNullOrEmpty(dataSource) && dataSource != ":memory:")
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
        }

        await db.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);

        // WAL: readers (web pages) never block the single writer (sync jobs), and vice versa.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct).ConfigureAwait(false);
    }
}
