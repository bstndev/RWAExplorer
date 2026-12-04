using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Core.Wallet;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Wallet;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Wallet;

/// <summary>Replies to wallet balance requests page by page, and records the pages asked for.</summary>
internal sealed class WalletPagesHandler : HttpMessageHandler
{
    private readonly Func<int, string> _bodyForPage;
    private readonly HttpStatusCode _status;

    public WalletPagesHandler(Func<int, string> bodyForPage, HttpStatusCode status = HttpStatusCode.OK)
    {
        _bodyForPage = bodyForPage;
        _status = status;
    }

    public List<Uri> Requests { get; } = new List<Uri>();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        string query = request.RequestUri!.Query;
        int pageIndex = query.IndexOf("page=", StringComparison.Ordinal);
        int page = 1;
        while (pageIndex >= 0)
        {
            // Skip "per_page=": only a "page=" at the start of a parameter counts.
            if (pageIndex == 0 || query[pageIndex - 1] == '&' || query[pageIndex - 1] == '?')
            {
                string value = query.Substring(pageIndex + 5).Split('&')[0];
                page = int.Parse(value, CultureInfo.InvariantCulture);
                break;
            }

            pageIndex = query.IndexOf("page=", pageIndex + 1, StringComparison.Ordinal);
        }

        var response = new HttpResponseMessage(_status)
        {
            Content = new StringContent(_bodyForPage(page), Encoding.UTF8, "application/json"),
        };
        return Task.FromResult(response);
    }
}

/// <summary>Synthetic wallet only (invented address and balances); the mints are real Solana RWA tokens.</summary>
public class WalletReaderTests
{
    private const string Wallet = SolanaAddressTests.FakeWallet;
    private const string PaxgMint = "5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW";
    private const string XautMint = "AymATz4TCL9sWNEEV9Kvyz45CHVhDZ6kUgjTJPzLpU9P";
    private const string NvdaxMint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";
    private const string UsdcMint = "EPjFWdd5AufqSSqeM2qN1xzybapC8G4wEGGkZwyTDt1v";

    private static async Task SeedCatalogAsync(TestDatabase database)
    {
        DateTime t0 = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        DateTime t1 = t0.AddHours(1);

        await using AppDbContext db = database.NewContext();
        db.Issuers.AddRange(
            new Issuer { Id = "paxos", Name = "Paxos", UpdatedAtUtc = t0 },
            new Issuer { Id = "tether", Name = "Tether", UpdatedAtUtc = t0 },
            new Issuer { Id = "xstocks", Name = "xStocks", UpdatedAtUtc = t0 });
        db.Rwas.AddRange(
            new Rwa { Id = "gold", Name = "Gold", Symbol = "xau", AssetType = "commodity", UpdatedAtUtc = t0 },
            new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "nvda", AssetType = "stock", UpdatedAtUtc = t0 });
        var paxg = new Token { RwaId = "gold", IssuerId = "paxos", Chain = Chains.Solana, Address = PaxgMint, Symbol = "PAXG", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
        var xaut = new Token { RwaId = "gold", IssuerId = "tether", Chain = Chains.Solana, Address = XautMint, Symbol = "XAUt0", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
        var nvdax = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = Chains.Solana, Address = NvdaxMint, Symbol = "NVDAx", FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
        // Same address on another chain: must not match a Solana balance.
        var otherChain = new Token { RwaId = "nvidia", IssuerId = "xstocks", Chain = "ethereum", Address = UsdcMint, FirstSeenAtUtc = t0, LastSeenAtUtc = t0 };
        db.Tokens.AddRange(paxg, xaut, nvdax, otherChain);
        await db.SaveChangesAsync();

        db.TokenSnapshots.AddRange(
            new TokenSnapshot { TokenId = paxg.Id, AtUtc = t0, ReferencePriceUsd = 1, LiquidityUsd = 1, LiquidityClass = LiquidityClass.Illiquid },
            new TokenSnapshot { TokenId = paxg.Id, AtUtc = t1, ReferencePriceUsd = 4_000, LiquidityUsd = 150_000, LiquidityClass = LiquidityClass.Thin },
            new TokenSnapshot { TokenId = xaut.Id, AtUtc = t1, ReferencePriceUsd = 4_000, LiquidityUsd = 1_000_000, LiquidityClass = LiquidityClass.Tradable });
        // NVDAx has no snapshot yet.
        await db.SaveChangesAsync();
    }

    private static (WalletReader Reader, WalletPagesHandler Handler, MemoryCache Cache) CreateReader(
        AppDbContext db, Func<int, string> bodyForPage, CoinGeckoPlan plan = CoinGeckoPlan.Pro, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new WalletPagesHandler(bodyForPage, status);
        IOptions<CoinGeckoOptions> options = Options.Create(new CoinGeckoOptions { Plan = plan, ApiKey = "test-key" });
        var client = new CoinGeckoClient(new HttpClient(handler), options);
        var cache = new MemoryCache(new MemoryCacheOptions());
        return (new WalletReader(client, db, cache), handler, cache);
    }

    /// <summary>A page of <paramref name="count"/> invented balances worth 1 USD each.</summary>
    private static string SyntheticPage(string prefix, int count)
    {
        var balances = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                balances.Append(',');
            }

            balances.Append(CultureInfo.InvariantCulture,
                $$"""{"network":"solana","address":"{{prefix}}{{i}}","symbol":"T{{i}}","balance":"1","price_usd":"1","value_usd":"1"}""");
        }

        return "{\"data\":{\"attributes\":{\"balances\":[" + balances + "]}}}";
    }

    [Fact]
    public async Task Balances_are_joined_with_the_latest_snapshot_of_held_rwa_tokens()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedCatalogAsync(database);
        await using AppDbContext db = database.NewContext();
        string fixture = Fixtures.Read("wallet-balances-synthetic.json");
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(db, page => fixture);
        using MemoryCache disposeCache = cache;

        WalletExposure exposure = await reader.GetExposureAsync(Wallet);

        Uri request = Assert.Single(handler.Requests); // 5 balances: a single short page
        Assert.Contains("networks=solana", request.Query, StringComparison.Ordinal);
        Assert.Contains("per_page=100&page=1", request.Query, StringComparison.Ordinal);

        Assert.Equal(3, exposure.TokenCount);
        Assert.Equal(2, exposure.RwaCount);
        Assert.Equal(3, exposure.IssuerCount);

        WalletRwaPosition paxg = exposure.Positions[0];
        Assert.Equal(PaxgMint, paxg.Mint);
        Assert.Equal("Paxos", paxg.IssuerName);
        Assert.Equal("Gold", paxg.RwaName);
        Assert.Equal("commodity", paxg.AssetType);
        Assert.Equal(5_000, paxg.ValueUsd); // 1.25 × latest reference price, not the older snapshot nor the API value
        Assert.Equal(LiquidityClass.Thin, paxg.LiquidityClass);
        Assert.Equal(5_000.0 / 150_000, paxg.PoolLiquidityShare!.Value, 9);

        WalletRwaPosition nvdax = exposure.Positions.Single(p => p.Mint == NvdaxMint);
        Assert.Equal(540, nvdax.ValueUsd); // no snapshot: value reported by the wallet API
        Assert.Equal(PositionValueSource.WalletApi, nvdax.ValueSource);
        Assert.Equal(LiquidityClass.NoData, nvdax.LiquidityClass);
        Assert.Null(nvdax.PoolLiquidityShare);

        Assert.Equal(7_540, exposure.RwaValueUsd);
        Assert.Equal(2, exposure.OtherTokens.Count); // USDC (only an Ethereum token has that address) and SOL
        Assert.Equal(1_218, exposure.OtherTokens.ValueUsd);
        Assert.Equal(8_758, exposure.WalletValueUsd);
        Assert.False(exposure.BalancesTruncated);
    }

    [Fact]
    public async Task Pages_are_read_until_a_short_page()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(
            db, page => SyntheticPage("Page" + page + "Token", page == 1 ? CoinGeckoClient.WalletBalancesPerPage : 3));
        using MemoryCache disposeCache = cache;

        WalletExposure exposure = await reader.GetExposureAsync(Wallet);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(103, exposure.OtherTokens.Count);
        Assert.Equal(103, exposure.WalletValueUsd);
        Assert.False(exposure.BalancesTruncated);
    }

    [Fact]
    public async Task Pages_are_capped_and_the_result_is_flagged_as_truncated()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(
            db, page => SyntheticPage("Page" + page + "Token", CoinGeckoClient.WalletBalancesPerPage));
        using MemoryCache disposeCache = cache;

        WalletExposure exposure = await reader.GetExposureAsync(Wallet);

        Assert.Equal(WalletReader.MaxPages, handler.Requests.Count);
        Assert.Equal(WalletReader.MaxPages * CoinGeckoClient.WalletBalancesPerPage, exposure.OtherTokens.Count);
        Assert.True(exposure.BalancesTruncated);
    }

    [Fact]
    public async Task A_page_with_no_new_mint_stops_the_loop()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        // An API that ignores the page parameter returns the same full page again.
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(
            db, page => SyntheticPage("Same", CoinGeckoClient.WalletBalancesPerPage));
        using MemoryCache disposeCache = cache;

        WalletExposure exposure = await reader.GetExposureAsync(Wallet);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(CoinGeckoClient.WalletBalancesPerPage, exposure.OtherTokens.Count);
    }

    [Fact]
    public async Task Unknown_wallet_gives_an_empty_exposure()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(
            db, page => """{"error":"not found"}""", status: HttpStatusCode.NotFound);
        using MemoryCache disposeCache = cache;

        WalletExposure exposure = await reader.GetExposureAsync(Wallet);

        Assert.Single(handler.Requests);
        Assert.False(exposure.HoldsRwa);
        Assert.Null(exposure.WalletValueUsd);
    }

    [Fact]
    public async Task Result_is_cached_in_memory_and_never_written_to_the_database()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await SeedCatalogAsync(database);
        await using AppDbContext db = database.NewContext();
        string fixture = Fixtures.Read("wallet-balances-synthetic.json");
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(db, page => fixture);
        using MemoryCache disposeCache = cache;
        int tokensBefore = await db.Tokens.CountAsync();
        int snapshotsBefore = await db.TokenSnapshots.CountAsync();

        WalletExposure first = await reader.GetExposureAsync(Wallet);
        WalletExposure second = await reader.GetExposureAsync("  " + Wallet + " ");

        Assert.Single(handler.Requests);
        Assert.Same(first, second);
        Assert.Equal(1, cache.Count);
        Assert.Equal(tokensBefore, await db.Tokens.CountAsync());
        Assert.Equal(snapshotsBefore, await db.TokenSnapshots.CountAsync());
        Assert.Equal(0, await db.SyncStates.CountAsync());
        Assert.Equal(0, await db.PulseReports.CountAsync());
    }

    [Fact]
    public async Task Invalid_address_is_rejected_without_any_api_call()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();
        (WalletReader reader, WalletPagesHandler handler, MemoryCache cache) = CreateReader(db, page => "{}");
        using MemoryCache disposeCache = cache;

        await Assert.ThrowsAsync<ArgumentException>(() => reader.GetExposureAsync("not-a-wallet"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Plan_restrictions_are_propagated()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using AppDbContext db = database.NewContext();

        // Demo plan: refused before any call.
        (WalletReader demoReader, WalletPagesHandler demoHandler, MemoryCache demoCache) = CreateReader(db, page => "{}", CoinGeckoPlan.Demo);
        using MemoryCache disposeDemoCache = demoCache;
        await Assert.ThrowsAsync<PlanRestrictedException>(() => demoReader.GetExposureAsync(Wallet));
        Assert.Empty(demoHandler.Requests);

        // Error 10005 from the API.
        const string body = """{"status":{"error_code":10005,"error_message":"You need a paid plan"}}""";
        (WalletReader proReader, _, MemoryCache proCache) = CreateReader(db, page => body, CoinGeckoPlan.Pro, HttpStatusCode.Unauthorized);
        using MemoryCache disposeProCache = proCache;
        await Assert.ThrowsAsync<PlanRestrictedException>(() => proReader.GetExposureAsync(Wallet));
        Assert.Equal(0, proCache.Count); // failures are not cached
    }
}
