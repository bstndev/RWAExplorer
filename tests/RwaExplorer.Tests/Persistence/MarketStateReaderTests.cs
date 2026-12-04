using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Persistence;

/// <summary>The "latest snapshot at or before a time" query runs real SQL on SQLite.</summary>
public class MarketStateReaderTests
{
    private static readonly DateTime Now = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Tolerance = TimeSpan.FromHours(6);

    /// <summary>
    /// Token A: snapshots 8 days ago, 7 days ago and now. Token B: only 20 days ago and now.
    /// Token C: first seen 2 days ago. An ethereum token with a snapshot now.
    /// </summary>
    private static async Task<TestDatabase> SeedAsync()
    {
        TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();

        db.Issuers.Add(new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = Now });
        db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = Now });
        var a = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintA", Symbol = "A", FirstSeenAtUtc = Now.AddDays(-30), LastSeenAtUtc = Now };
        var b = new Token { RwaId = "nvidia", IssuerId = null, Chain = Chains.Solana, Address = "MintB", Symbol = "B", FirstSeenAtUtc = Now.AddDays(-30), LastSeenAtUtc = Now };
        var c = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintC", Symbol = "C", FirstSeenAtUtc = Now.AddDays(-2), LastSeenAtUtc = Now };
        var other = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = "ethereum", Address = "0xabc", FirstSeenAtUtc = Now.AddDays(-30), LastSeenAtUtc = Now };
        db.Tokens.AddRange(a, b, c, other);
        await db.SaveChangesAsync();

        db.TokenSnapshots.AddRange(
            Snapshot(a.Id, Now.AddDays(-8), 100),
            Snapshot(a.Id, Now.AddDays(-7).AddHours(-1), 200),
            Snapshot(a.Id, Now, 300),
            Snapshot(b.Id, Now.AddDays(-20), 1_000),
            Snapshot(b.Id, Now, 2_000),
            Snapshot(c.Id, Now.AddDays(-2), 50),
            Snapshot(other.Id, Now, 9_999));
        await db.SaveChangesAsync();
        return database;
    }

    private static TokenSnapshot Snapshot(int tokenId, DateTime at, double value)
    {
        return new TokenSnapshot
        {
            TokenId = tokenId,
            AtUtc = at,
            SolanaValueUsd = value,
            ValueStatus = ValueStatus.Ok,
            LiquidityUsd = value / 10,
            LiquidityClass = LiquidityClass.Thin,
            PriceChange24hPct = 1.5,
        };
    }

    [Fact]
    public async Task Week_ago_state_takes_each_token_latest_snapshot_before_that_time_within_tolerance()
    {
        await using TestDatabase database = await SeedAsync();
        await using AppDbContext db = database.NewContext();
        var reader = new MarketStateReader(db);

        MarketState? weekAgo = await reader.StateAtAsync(Now.AddDays(-7), Tolerance);

        Assert.NotNull(weekAgo);
        // A: the snapshot 7 days and 1 hour ago (not the older one, not today's). B: 20 days old, left out. C: not yet seen.
        TokenStateRow only = Assert.Single(weekAgo.Tokens);
        Assert.Equal("MintA", only.Mint);
        Assert.Equal(200, only.SolanaValueUsd);
        Assert.Equal(Now.AddDays(-7).AddHours(-1), weekAgo.AtUtc);
        Assert.Equal(200, weekAgo.Summary.Totals.ValueUsd);
    }

    [Fact]
    public async Task Current_state_has_every_solana_token_with_its_rwa_and_issuer()
    {
        await using TestDatabase database = await SeedAsync();
        await using AppDbContext db = database.NewContext();
        var reader = new MarketStateReader(db);

        MarketState? now = await reader.StateAtAsync(Now, Tolerance);

        Assert.NotNull(now);
        // C: its only snapshot is 2 days old, beyond the tolerance: its current state is unknown.
        Assert.Equal("MintA,MintB", string.Join(",", now.Tokens.Select(t => t.Mint)));
        Assert.Equal(Now, now.AtUtc);
        Assert.Equal(2_300, now.Summary.Totals.ValueUsd);
        TokenStateRow a = now.Tokens[0];
        Assert.Equal("xStocks", a.IssuerName);
        Assert.Equal("NVIDIA", a.RwaName);
        Assert.Equal(1.5, a.PriceChange24hPct);
        Assert.Equal(Now.AddDays(-30), a.FirstSeenAtUtc);
        Assert.Equal(DateTimeKind.Utc, a.FirstSeenAtUtc.Kind);
    }

    [Fact]
    public async Task Returns_null_when_no_snapshot_is_close_enough()
    {
        await using TestDatabase database = await SeedAsync();
        await using AppDbContext db = database.NewContext();
        var reader = new MarketStateReader(db);

        Assert.Null(await reader.StateAtAsync(Now.AddDays(-12), Tolerance));
        Assert.Null(await reader.StateAtAsync(Now.AddDays(-60), Tolerance));
    }

    [Fact]
    public async Task Empty_database_gives_null()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();

        Assert.Null(await new MarketStateReader(db).StateAtAsync(Now, Tolerance));
    }
}
