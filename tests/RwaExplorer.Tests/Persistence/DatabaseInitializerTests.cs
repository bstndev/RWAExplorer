using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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

    [Fact]
    public async Task Migrating_from_the_previous_version_keeps_the_data_and_takes_a_backup_first()
    {
        DateTime at = new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);

        // Database as the previous version left it: schema at DropDailyMetrics, with data.
        await using (AppDbContext db = NewContext())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            await db.GetService<IMigrator>().MigrateAsync("DropDailyMetrics");
            db.Issuers.Add(new Issuer { Id = "xstocks-ecosystem", Name = "xStocks" });
            db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "NVDA", AssetType = "stock" });
            await db.SaveChangesAsync();
            var token = new Token { RwaId = "nvidia", IssuerId = "xstocks-ecosystem", Chain = Chains.Solana, Address = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh" };
            db.Tokens.Add(token);
            await db.SaveChangesAsync();
            db.TokenSnapshots.Add(new TokenSnapshot { TokenId = token.Id, AtUtc = at, OnchainPriceUsd = 180, ValueStatus = ValueStatus.Ok });
            await db.SaveChangesAsync();

            // Depth rows in the old history shape (several per token): replaced by the "latest state" table.
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO TokenDepths (TokenId, AtUtc, CostToMoveUp2PctUsd) VALUES ({0}, '2026-12-04 07:00:00', 10), ({0}, '2026-12-04 08:00:00', 20);",
                token.Id);
        }

        SqliteConnection.ClearAllPools();
        await using (AppDbContext db = NewContext())
        {
            DatabaseInitResult result = await DatabaseInitializer.InitializeAsync(db);

            Assert.Contains(result.AppliedMigrations, m => m.EndsWith("_TokenDepthLatest", StringComparison.Ordinal));
            Assert.NotNull(result.BackupPath);
            Assert.True(File.Exists(result.BackupPath));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

            Assert.Equal("xStocks", (await db.Issuers.SingleAsync()).Name);
            Assert.Equal("stock", (await db.Rwas.SingleAsync()).AssetType);
            Token token = await db.Tokens.SingleAsync();
            Assert.Equal("nvidia", token.RwaId);
            TokenSnapshot snapshot = await db.TokenSnapshots.SingleAsync();
            Assert.Equal(180, snapshot.OnchainPriceUsd);
            Assert.Equal(ValueStatus.Ok, snapshot.ValueStatus);
            Assert.Equal(0, await db.TokenDepths.CountAsync());

            // The new tables work, including the cascade from the depth to its pools.
            var depth = new TokenDepth { TokenId = token.Id, FetchedAtUtc = at, CostToMoveUp2PctUsd = 100, PoolCount = 1, CountedPoolCount = 1 };
            depth.Pools.Add(new TokenDepthPool { MarketName = "Orca", CostToMoveUp2PctUsd = 100 });
            db.TokenDepths.Add(depth);
            await db.SaveChangesAsync();
            await db.TokenDepths.ExecuteDeleteAsync();
            Assert.Equal(0, await db.TokenDepthPools.CountAsync());
        }
    }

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
