using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Persistence;

/// <summary>The matrix reader runs real SQL on SQLite: joins and the "latest snapshot per token" query must translate.</summary>
public class MatrixReaderTests
{
    [Fact]
    public async Task Reads_the_latest_snapshot_of_each_solana_token_with_its_rwa_and_issuer()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        DateTime t0 = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        DateTime t1 = t0.AddHours(1);

        await using (AppDbContext db = database.NewContext())
        {
            db.Issuers.AddRange(
                new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = t0 },
                new Issuer { Id = "ondo", Name = "Ondo", UpdatedAtUtc = t0 });
            db.Rwas.AddRange(
                new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = t0 },
                new Rwa { Id = "gold", Name = "Gold", Symbol = "xau", AssetType = "commodity", UpdatedAtUtc = t0 });
            var a = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintA", Symbol = "NVDAx", FirstSeenAtUtc = t0, LastSeenAtUtc = t1 };
            var b = new Token { RwaId = "nvidia", IssuerId = "ondo", Chain = Chains.Solana, Address = "MintB", Symbol = "NVDAon", FirstSeenAtUtc = t0, LastSeenAtUtc = t1 };
            var noIssuer = new Token { RwaId = "gold", IssuerId = null, Chain = Chains.Solana, Address = "MintG", FirstSeenAtUtc = t0, LastSeenAtUtc = t1 };
            var other = new Token { RwaId = "nvidia", IssuerId = "ondo", Chain = "ethereum", Address = "0xabc", FirstSeenAtUtc = t0, LastSeenAtUtc = t1 };
            db.Tokens.AddRange(a, b, noIssuer, other);
            await db.SaveChangesAsync();

            db.TokenSnapshots.AddRange(
                new TokenSnapshot { TokenId = a.Id, AtUtc = t0, SolanaValueUsd = 111, ValueStatus = ValueStatus.Ok, LiquidityUsd = 1, LiquidityClass = LiquidityClass.Illiquid },
                new TokenSnapshot
                {
                    TokenId = a.Id, AtUtc = t1, ReferencePriceUsd = 180, OnchainPriceUsd = 181, SolanaValueUsd = 1_000,
                    ValueStatus = ValueStatus.Ok, LiquidityUsd = 300, LiquidityClass = LiquidityClass.Tradable,
                    Volume24hUsd = 50, PriceChange24hPct = 2.5, PriceAnomaly = true,
                },
                new TokenSnapshot { TokenId = b.Id, AtUtc = t0, SolanaValueUsd = 500, ValueStatus = ValueStatus.Capped, LiquidityUsd = 100, LiquidityClass = LiquidityClass.Thin },
                new TokenSnapshot { TokenId = noIssuer.Id, AtUtc = t1, SolanaValueUsd = 50, ValueStatus = ValueStatus.Ok, LiquidityUsd = 5, LiquidityClass = LiquidityClass.Illiquid },
                new TokenSnapshot { TokenId = other.Id, AtUtc = t1, SolanaValueUsd = 9_999, ValueStatus = ValueStatus.Ok, LiquidityUsd = 9_999, LiquidityClass = LiquidityClass.Tradable });
            await db.SaveChangesAsync();
        }

        await using AppDbContext readDb = database.NewContext();
        var reader = new MatrixReader(readDb);

        IReadOnlyList<TokenStateRow> rows = await reader.LatestRowsAsync();
        Assert.Equal(3, rows.Count);
        TokenStateRow nvdax = rows.Single(r => r.Mint == "MintA");
        Assert.Equal("NVDAx", nvdax.Symbol);
        Assert.Equal("NVIDIA", nvdax.RwaName);
        Assert.Equal("nvda", nvdax.RwaSymbol);
        Assert.Equal("stock", nvdax.AssetType);
        Assert.Equal("xStocks", nvdax.IssuerName);
        Assert.Equal(1_000, nvdax.SolanaValueUsd);
        Assert.Equal(180, nvdax.PriceUsd);
        Assert.Equal(50, nvdax.Volume24hUsd);
        Assert.Equal(2.5, nvdax.PriceChange24hPct);
        Assert.True(nvdax.PriceAnomaly);
        Assert.Equal(t1, nvdax.SnapshotAtUtc);
        Assert.Equal(DateTimeKind.Utc, nvdax.SnapshotAtUtc.Kind);
        Assert.Null(rows.Single(r => r.Mint == "MintG").IssuerName);

        RwaIssuerMatrix matrix = await reader.BuildAsync(MatrixFilter.None);
        Assert.Equal("nvidia,gold", string.Join(",", matrix.Rows.Select(r => r.RwaId)));
        Assert.Equal("xstocks,ondo," + MarketAggregator.UnknownKey, string.Join(",", matrix.Columns.Select(c => c.IssuerId)));
        Assert.Equal(1, matrix.Facts.MultiIssuerRwaCount);
        Assert.Equal(0.75, matrix.Facts.MultiIssuerRwas[0].MostLiquidShare!.Value, 6);

        RwaIssuerMatrix commodities = await reader.BuildAsync(new MatrixFilter { AssetTypes = new List<string> { "commodity" } });
        Assert.Equal("gold", commodities.Rows.Single().RwaId);
    }

    [Fact]
    public async Task Empty_database_gives_an_empty_matrix()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        var reader = new MatrixReader(db);

        RwaIssuerMatrix matrix = await reader.BuildAsync(MatrixFilter.None);

        Assert.Empty(matrix.Rows);
        Assert.Empty(matrix.Columns);
    }
}
