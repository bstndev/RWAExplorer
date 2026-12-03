using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Tests.Persistence;

/// <summary>Real SQLite files: seed copy, backups and migrations only exist for file databases.</summary>
public sealed class DatabaseInitializerTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rwaexplorer-tests", Guid.NewGuid().ToString("N"));

    private string DatabasePath
    {
        get { return Path.Combine(_directory, "data", "rwaexplorer.db"); }
    }

    private string SeedPath
    {
        get { return Path.Combine(_directory, "seed", "rwaexplorer.seed.db"); }
    }

    private AppDbContext NewContext(string? path = null)
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path ?? DatabasePath}")
            .Options;
        return new AppDbContext(options);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task Creates_the_database_with_all_migrations_and_no_backup()
    {
        await using AppDbContext db = NewContext();

        DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db);

        Assert.False(result.SeedCopied);
        Assert.Null(result.BackupPath);
        Assert.NotEmpty(result.AppliedMigrations);
        Assert.True(File.Exists(DatabasePath));
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Restarting_keeps_the_data_and_applies_nothing()
    {
        await using (AppDbContext db = NewContext())
        {
            await DatabaseInitializer.InitializeAsync(db);
            db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
            await db.SaveChangesAsync();
        }

        await using (AppDbContext db = NewContext())
        {
            DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db);
            Assert.Empty(result.AppliedMigrations);
            Assert.Null(result.BackupPath);
            Assert.Equal(1, await db.Issuers.CountAsync());
        }
    }

    [Fact]
    public async Task Copies_the_seed_when_no_database_exists_and_never_modifies_it()
    {
        await CreateSeedAsync();
        string seedHash = Hash(SeedPath);

        await using (AppDbContext db = NewContext())
        {
            DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db, SeedPath);
            Assert.True(result.SeedCopied);
            Assert.Equal("xStocks", (await db.Issuers.SingleAsync()).Name);

            // The app writes to its own copy only.
            db.Issuers.Add(new Issuer { Id = "ondo-tokenized-assets", Name = "Ondo" });
            await db.SaveChangesAsync();
        }

        SqliteConnection.ClearAllPools();
        Assert.Equal(seedHash, Hash(SeedPath));
    }

    [Fact]
    public async Task Does_not_copy_the_seed_over_an_existing_database()
    {
        await CreateSeedAsync();
        await using (AppDbContext db = NewContext())
        {
            await DatabaseInitializer.InitializeAsync(db); // empty database, no seed
        }

        await using (AppDbContext db = NewContext())
        {
            DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db, SeedPath);
            Assert.False(result.SeedCopied);
            Assert.Equal(0, await db.Issuers.CountAsync());
        }
    }

    [Fact]
    public async Task Missing_seed_file_is_not_an_error()
    {
        await using AppDbContext db = NewContext();

        DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db, Path.Combine(_directory, "nope.db"));

        Assert.False(result.SeedCopied);
    }

    // TODO (second migration): "N-1 → N keeps the data and takes a backup first" — needs a real older migration.

    [Fact]
    public async Task A_legacy_database_without_migration_history_is_backed_up_then_recreated()
    {
        // Database created by EnsureCreated (before migrations existed), with data.
        await using (AppDbContext db = NewContext())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            await db.Database.EnsureCreatedAsync();
            db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
            await db.SaveChangesAsync();
        }

        await using (AppDbContext db = NewContext())
        {
            DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db);

            Assert.NotNull(result.BackupPath);
            Assert.Contains(".legacy-", Path.GetFileName(result.BackupPath), StringComparison.Ordinal);
            Assert.NotEmpty(result.AppliedMigrations);
            Assert.Equal(0, await db.Issuers.CountAsync());

            await using AppDbContext old = NewContext(result.BackupPath);
            Assert.Equal("xStocks", (await old.Issuers.SingleAsync()).Name);
        }
    }

    private async Task CreateSeedAsync()
    {
        await using AppDbContext seed = NewContext(SeedPath);
        await DatabaseInitializer.InitializeAsync(seed);
        seed.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
        await seed.SaveChangesAsync();
        await seed.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
        SqliteConnection.ClearAllPools();
    }

    private static string Hash(string path)
    {
        return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    }
}
