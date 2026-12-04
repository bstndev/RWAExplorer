using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Persistence;

/// <summary>The reader runs real SQL on SQLite: the "latest snapshot per token" query must translate and be right.</summary>
public class MarketReaderTests
{
    [Fact]
    public async Task Reads_only_the_latest_snapshot_of_each_token_and_aggregates_it()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        DateTime t0 = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        DateTime t1 = t0.AddHours(1);

        await using (AppDbContext db = database.NewContext())
        {
            db.Issuers.AddRange(
                new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = t0 },
                new Issuer { Id = "ondo", Name = "Ondo", UpdatedAtUtc = t0 });
            db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = t0 });
            var a = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintA", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
            var b = new Token { RwaId = "nvidia", IssuerId = "ondo", Chain = Chains.Solana, Address = "MintB", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
            var other = new Token { RwaId = "nvidia", IssuerId = "ondo", Chain = "ethereum", Address = "0xabc", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
            db.Tokens.AddRange(a, b, other);
            await db.SaveChangesAsync();

            db.TokenSnapshots.AddRange(
                // A: an old snapshot (must be ignored) and a recent one.
                new TokenSnapshot { TokenId = a.Id, AtUtc = t0, SolanaValueUsd = 111, ValueStatus = ValueStatus.Ok, LiquidityUsd = 1, LiquidityClass = LiquidityClass.Illiquid },
                new TokenSnapshot { TokenId = a.Id, AtUtc = t1, SolanaValueUsd = 1_000, ValueStatus = ValueStatus.Ok, LiquidityUsd = 100, LiquidityClass = LiquidityClass.Thin },
                // B: a single snapshot, older than A's latest.
                new TokenSnapshot { TokenId = b.Id, AtUtc = t0, SolanaValueUsd = 500, ValueStatus = ValueStatus.Capped, LiquidityUsd = 50, LiquidityClass = LiquidityClass.Tradable },
                // Not a Solana token: ignored.
                new TokenSnapshot { TokenId = other.Id, AtUtc = t1, SolanaValueUsd = 9_999, ValueStatus = ValueStatus.Ok, LiquidityUsd = 9_999, LiquidityClass = LiquidityClass.Tradable });
            await db.SaveChangesAsync();
        }

        await using AppDbContext readDb = database.NewContext();
        var reader = new MarketReader(readDb);

        IReadOnlyList<TokenMarketRow> rows = await reader.LatestRowsAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(1_500, rows.Sum(r => r.SolanaValueUsd));
        Assert.DoesNotContain(rows, r => r.SolanaValueUsd == 111 || r.SolanaValueUsd == 9_999);
        Assert.All(rows, r => Assert.Equal("stock", r.AssetType));

        MarketSummary summary = await reader.SummaryAsync();
        Assert.Equal(1_500, summary.Totals.ValueUsd);
        Assert.Equal(150, summary.Totals.LiquidityUsd);
        Assert.Equal(1, summary.MultiIssuerRwaCount);
        Assert.Equal(t1, await reader.DataAsOfAsync());
    }

    [Fact]
    public async Task Empty_database_gives_an_empty_summary_and_no_date()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        var reader = new MarketReader(db);

        Assert.Empty(await reader.LatestRowsAsync());
        Assert.Equal(0, (await reader.SummaryAsync()).Totals.TokenCount);
        Assert.Null(await reader.DataAsOfAsync());
    }
}
