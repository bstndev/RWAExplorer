using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Tests.Persistence;

/// <summary>Uses a real SQLite file: the recreation path (backup, delete, create) only exists for files.</summary>
public sealed class DatabaseInitializerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rwaexplorer-tests", Guid.NewGuid().ToString("N"));

    private string DatabasePath => Path.Combine(_directory, "rwaexplorer.db");

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={DatabasePath}").Options);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Creates_the_folder_and_the_database_without_any_backup()
    {
        await using var db = NewContext();

        var backup = await DatabaseInitializer.InitializeAsync(db);

        Assert.Null(backup);
        Assert.True(File.Exists(DatabasePath));
        Assert.Equal(0, await db.Tokens.CountAsync());
    }

    [Fact]
    public async Task Restarting_with_the_same_schema_keeps_the_data()
    {
        await using (var db = NewContext())
        {
            await DatabaseInitializer.InitializeAsync(db);
            db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
            await db.SaveChangesAsync();
        }

        await using (var db = NewContext())
        {
            Assert.Null(await DatabaseInitializer.InitializeAsync(db));
            Assert.Equal(1, await db.Issuers.CountAsync());
        }
    }

    [Fact]
    public async Task A_schema_change_backs_up_the_old_database_before_recreating_it()
    {
        await using (var db = NewContext())
        {
            await DatabaseInitializer.InitializeAsync(db);
            db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("PRAGMA user_version = 1;"); // simulate an older schema
        }

        await using (var db = NewContext())
        {
            var backup = await DatabaseInitializer.InitializeAsync(db);

            // New database: current schema, empty.
            Assert.Equal(0, await db.Issuers.CountAsync());

            // Backup: complete copy of the old data, named after the old version.
            Assert.NotNull(backup);
            Assert.True(File.Exists(backup));
            Assert.Contains(".v1-", Path.GetFileName(backup), StringComparison.Ordinal);
            await using var old = new SqliteConnection($"Data Source={backup};Mode=ReadOnly");
            await old.OpenAsync();
            await using var command = old.CreateCommand();
            command.CommandText = "SELECT Name FROM Issuers";
            Assert.Equal("xStocks", await command.ExecuteScalarAsync());
        }
    }
}
