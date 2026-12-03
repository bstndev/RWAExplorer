using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Tests.Persistence;

public sealed class SeedExporterTests : IDisposable
{
    private static readonly DateTime Latest = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rwaexplorer-tests", Guid.NewGuid().ToString("N"));

    private static AppDbContext Context(string path)
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path}")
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

    /// <summary>15-minute snapshots for 10 days, for <paramref name="tokens"/> tokens.</summary>
    private static List<(int TokenId, DateTime AtUtc)> EveryQuarterHour(int tokens, int days)
    {
        var snapshots = new List<(int TokenId, DateTime AtUtc)>();
        for (int tokenId = 1; tokenId <= tokens; tokenId++)
        {
            for (int i = 0; i <= days * 96; i++)
            {
                snapshots.Add((tokenId, Latest.AddMinutes(-15 * i)));
            }
        }

        return snapshots;
    }

    [Fact]
    public void Thinning_keeps_15_min_for_48h_then_hourly_until_7_days_then_daily()
    {
        List<(int TokenId, DateTime AtUtc)> snapshots = EveryQuarterHour(tokens: 1, days: 10);
        HashSet<(int TokenId, DateTime AtUtc)> removed = SeedExporter.SnapshotsToRemove(snapshots, Latest).ToHashSet();
        List<DateTime> kept = snapshots.Where(s => !removed.Contains(s)).Select(s => s.AtUtc).ToList();

        int full = kept.Count(at => Latest - at <= TimeSpan.FromHours(48));
        int hourly = kept.Count(at => Latest - at > TimeSpan.FromHours(48) && Latest - at <= TimeSpan.FromDays(7));
        int daily = kept.Count(at => Latest - at > TimeSpan.FromDays(7));

        Assert.Equal((48 * 4) + 1, full);           // every snapshot of the last 48 h
        Assert.InRange(hourly, (5 * 24) - 1, (5 * 24) + 1); // ~1 per hour over 5 days
        Assert.InRange(daily, 3, 4);                 // ~1 per day beyond 7 days
        Assert.True(snapshots.Count > kept.Count * 2);
    }

    [Fact]
    public void Thinning_is_per_token()
    {
        List<(int TokenId, DateTime AtUtc)> snapshots = EveryQuarterHour(tokens: 2, days: 10);
        List<(int TokenId, DateTime AtUtc)> removed = SeedExporter.SnapshotsToRemove(snapshots, Latest);

        List<int> keptPerToken = snapshots.Except(removed).GroupBy(s => s.TokenId).Select(g => g.Count()).ToList();
        Assert.Equal(keptPerToken[0], keptPerToken[1]);
    }

    [Fact]
    public async Task Export_writes_a_thinned_self_contained_copy_with_an_empty_sync_journal()
    {
        string sourcePath = Path.Combine(_directory, "data", "rwaexplorer.db");
        string seedPath = Path.Combine(_directory, "seed", "rwaexplorer.seed.db");
        int sourceSnapshots;

        await using (AppDbContext source = Context(sourcePath))
        {
            await DatabaseInitializer.InitializeAsync(source);
            source.Rwas.Add(new Rwa { Id = "gold", Name = "Gold", Symbol = "xau" });
            var token = new Token { RwaId = "gold", Chain = Chains.Solana, Address = "Mint", FirstSeenAtUtc = Latest, LastSeenAtUtc = Latest };
            source.Tokens.Add(token);
            await source.SaveChangesAsync();
            foreach ((int _, DateTime at) in EveryQuarterHour(tokens: 1, days: 10))
            {
                source.TokenSnapshots.Add(new TokenSnapshot { TokenId = token.Id, AtUtc = at, LiquidityUsd = 1, SolanaSupply = 1 });
            }

            source.SyncStates.Add(new SyncState { JobName = "market", LastSucceededAtUtc = Latest });
            await source.SaveChangesAsync();
            sourceSnapshots = await source.TokenSnapshots.CountAsync();

            SeedExportResult result = await SeedExporter.ExportAsync(source, seedPath);

            Assert.Equal(Latest, result.DataAsOfUtc);
            Assert.Equal(sourceSnapshots, result.SnapshotsKept + result.SnapshotsRemoved);
            Assert.True(result.SnapshotsRemoved > 0);
            Assert.True(File.Exists(seedPath));
            Assert.False(File.Exists(seedPath + "-wal"));
        }

        // Source untouched.
        await using (AppDbContext source = Context(sourcePath))
        {
            Assert.Equal(sourceSnapshots, await source.TokenSnapshots.CountAsync());
            Assert.Equal(1, await source.SyncStates.CountAsync());
        }

        // Seed: thinned, catalog kept, sync journal empty (jobs are due if sync is turned on), rollback journal.
        await using (AppDbContext seed = Context(seedPath))
        {
            Assert.True(await seed.TokenSnapshots.CountAsync() < sourceSnapshots);
            Assert.Equal(1, await seed.Tokens.CountAsync());
            Assert.Equal(0, await seed.SyncStates.CountAsync());

            await using var connection = new SqliteConnection($"Data Source={seedPath}");
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("delete", await command.ExecuteScalarAsync());
        }
    }
}
