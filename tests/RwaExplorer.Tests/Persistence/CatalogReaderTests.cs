using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Persistence;

/// <summary>The catalog reader runs real SQL on SQLite.</summary>
public class CatalogReaderTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private static async Task<(int A, int B)> SeedAsync(TestDatabase database)
    {
        await using AppDbContext db = database.NewContext();
        db.Issuers.Add(new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = T0 });
        db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = T0 });
        var a = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = "MintAbc", Symbol = "NVDAx", FirstSeenAtUtc = T0, LastSeenAtUtc = T0 };
        var b = new Token { RwaId = "nvidia", IssuerId = null, Chain = Chains.Solana, Address = "MintDef", FirstSeenAtUtc = T0, LastSeenAtUtc = T0 };
        var evm = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = "ethereum", Address = "0xabc", FirstSeenAtUtc = T0, LastSeenAtUtc = T0 };
        db.Tokens.AddRange(a, b, evm);
        await db.SaveChangesAsync();

        db.TokenSnapshots.AddRange(
            new TokenSnapshot { TokenId = a.Id, AtUtc = T0.AddDays(-100), ReferencePriceUsd = 1, SolanaValueUsd = 1, ValueStatus = ValueStatus.Ok },
            new TokenSnapshot { TokenId = a.Id, AtUtc = T0.AddHours(2), ReferencePriceUsd = 181, SolanaValueUsd = 1_810, ValueStatus = ValueStatus.Ok },
            new TokenSnapshot { TokenId = a.Id, AtUtc = T0, ReferencePriceUsd = 180, SolanaValueUsd = 1_800, ValueStatus = ValueStatus.Ok },
            new TokenSnapshot { TokenId = b.Id, AtUtc = T0, OnchainPriceUsd = 175, SolanaValueUsd = 99, ValueStatus = ValueStatus.Unverified });
        db.SyncStates.Add(new SyncState { JobName = "market", LastSucceededAtUtc = T0, LastItemCount = 2 });
        await db.SaveChangesAsync();
        return (a.Id, b.Id);
    }

    [Fact]
    public async Task Finds_solana_tokens_by_exact_mint_with_their_rwa_and_issuer()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedAsync(database);
        await using AppDbContext db = database.NewContext();
        var reader = new CatalogReader(db);

        Token? token = await reader.FindTokenAsync("MintAbc");
        Assert.NotNull(token);
        Assert.Equal("NVIDIA", token.Rwa!.Name);
        Assert.Equal("xStocks", token.Issuer!.Name);

        // Base58 is case-sensitive: another case is another mint.
        Assert.Null(await reader.FindTokenAsync("mintabc"));
        Assert.Null(await reader.FindTokenAsync("0xabc"));
        Assert.Null(await reader.FindTokenAsync(" "));

        Assert.NotNull(await reader.FindRwaAsync("nvidia"));
        Assert.Null(await reader.FindRwaAsync("nope"));
        Assert.NotNull(await reader.FindIssuerAsync("xstocks"));
        Assert.Null(await reader.FindIssuerAsync("nope"));
    }

    [Fact]
    public async Task History_is_sorted_limited_to_the_period_and_keeps_only_verified_values()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        (int a, int b) = await SeedAsync(database);
        await using AppDbContext db = database.NewContext();
        var reader = new CatalogReader(db);

        IReadOnlyDictionary<int, IReadOnlyList<TokenHistoryPoint>> history =
            await reader.HistoryAsync(new[] { a, b, 999 }, T0.AddDays(-90));

        Assert.Equal("180,181", string.Join(",", history[a].Select(p => p.PriceUsd!.Value)));
        Assert.Equal(DateTimeKind.Utc, history[a][0].AtUtc.Kind);
        Assert.Equal(T0, history[a][0].AtUtc);
        Assert.Equal(175, history[b].Single().PriceUsd);
        Assert.Null(history[b].Single().ValueUsd);
        Assert.Empty(history[999]);
    }

    [Fact]
    public async Task Latest_rows_and_sync_states_come_from_the_database()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedAsync(database);
        await using AppDbContext db = database.NewContext();
        var reader = new CatalogReader(db);

        IReadOnlyList<TokenStateRow> rows = await reader.LatestRowsAsync();
        Assert.Equal(2, rows.Count);
        Assert.Equal(181, rows.Single(r => r.Mint == "MintAbc").PriceUsd);

        ValueCoverage coverage = TokenCatalog.Coverage(rows);
        Assert.Equal(1, coverage.Verified);
        Assert.Equal(1, coverage.Unverified);

        Assert.Equal("market", (await reader.SyncStatesAsync()).Single().JobName);
    }
}
