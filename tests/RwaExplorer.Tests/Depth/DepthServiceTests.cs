using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Depth;

/// <summary>On-demand depth against the real nvidia tickers payload and a real SQLite database.</summary>
public sealed class DepthServiceTests : IAsyncLifetime
{
    private const string NvdaxMint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";
    private const string BackpackNvdaMint = "NVDAVuiB7hwd3m5Wa1JuHNovPaPG6BH1QNztbKFxNjv";
    private const string OndoNvdaMint = "gEGtLTPNQ7jcg25zTetkbmF7teoDLcrfTnQfmn2ondo";
    private const string ThinMint = "ThinMint1111111111111111111111111111111111";

    private readonly ManualTimeProvider _time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeCoinGeckoClient _client = new FakeCoinGeckoClient();
    private readonly RwaTickersDto _nvidiaPage = Fixtures.Deserialize<RwaTickersDto>("rwas-nvidia-tickers.json");
    private readonly List<int> _pagesRequested = new List<int>();
    private TestDatabase _database = null!;
    private ServiceProvider _services = null!;

    public async Task InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseSqlite(_database.Connection))
            .AddSingleton<ICoinGeckoClient>(_client)
            .BuildServiceProvider();

        // nvidia: one full page, then an empty one.
        _client.Tickers = (rwaId, page, ct) =>
        {
            _pagesRequested.Add(page);
            RwaTickersDto empty = new RwaTickersDto("Nvidia", new List<TickerDto>());
            return Task.FromResult<RwaTickersDto?>(page == 1 ? _nvidiaPage : empty);
        };

        await using AppDbContext db = _database.NewContext();
        db.Rwas.Add(new Rwa { Id = "nvidia", Name = "NVIDIA", Symbol = "NVDA" });
        db.Rwas.Add(new Rwa { Id = "apple", Name = "Apple", Symbol = "AAPL" });
        db.Tokens.Add(NewToken("nvidia", Chains.Solana, NvdaxMint));
        db.Tokens.Add(NewToken("nvidia", Chains.Solana, BackpackNvdaMint));
        db.Tokens.Add(NewToken("nvidia", Chains.Solana, OndoNvdaMint));
        db.Tokens.Add(NewToken("nvidia", "ethereum", "0x2d1f7226bd1f780af6b9a49dcc0ae00e8df4bdee"));
        db.Tokens.Add(NewToken("apple", "ethereum", "0x9d275685dc284c8eb1c79f6aba7a63dc75ec890a"));
        db.Rwas.Add(new Rwa { Id = "thin", Name = "Thin", Symbol = "THIN" });
        db.Tokens.Add(NewToken("thin", Chains.Solana, ThinMint));
        await db.SaveChangesAsync();

        // nvidia: one version over the $5k liquidity threshold. thin: liquid a day ago, not any more.
        DateTime now = _time.Now.UtcDateTime;
        int nvdax = (await db.Tokens.SingleAsync(t => t.Address == NvdaxMint)).Id;
        int backpack = (await db.Tokens.SingleAsync(t => t.Address == BackpackNvdaMint)).Id;
        int thin = (await db.Tokens.SingleAsync(t => t.Address == ThinMint)).Id;
        db.TokenSnapshots.Add(new TokenSnapshot { TokenId = nvdax, AtUtc = now, LiquidityUsd = 80_000 });
        db.TokenSnapshots.Add(new TokenSnapshot { TokenId = backpack, AtUtc = now, LiquidityUsd = 1_000 });
        db.TokenSnapshots.Add(new TokenSnapshot { TokenId = thin, AtUtc = now.AddDays(-1), LiquidityUsd = 10_000 });
        db.TokenSnapshots.Add(new TokenSnapshot { TokenId = thin, AtUtc = now, LiquidityUsd = 4_999 });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    private static Token NewToken(string rwaId, string chain, string address)
    {
        return new Token { RwaId = rwaId, Chain = chain, Address = address };
    }

    private DepthService NewService(bool syncEnabled = true, double minLiquidityUsd = 5_000)
    {
        return new DepthService(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _time,
            Options.Create(new SyncOptions { Enabled = syncEnabled }),
            Options.Create(new DepthOptions { MaxAgeMinutes = 60, FailureBackoffMinutes = 15, MinLiquidityUsd = minLiquidityUsd }),
            NullLogger<DepthService>.Instance);
    }

    private async Task<int> TokenIdAsync(string mint)
    {
        await using AppDbContext db = _database.NewContext();
        return (await db.Tokens.SingleAsync(t => t.Address == mint)).Id;
    }

    [Fact]
    public async Task First_view_fetches_every_page_and_stores_the_depth_of_each_solana_token()
    {
        using DepthService service = NewService();

        bool refreshed = await service.RefreshIfStaleAsync("nvidia");

        Assert.True(refreshed);
        Assert.Equal(new List<int> { 1, 2 }, _pagesRequested);

        IReadOnlyList<TokenDepth> depths = await service.GetAsync("nvidia");
        Assert.Equal(3, depths.Count); // the Ethereum version has no depth row
        Assert.All(depths, d => Assert.Equal(_time.Now.UtcDateTime, d.FetchedAtUtc));

        TokenDepth nvdax = Assert.Single(depths, d => d.Token!.Address == NvdaxMint);
        Assert.Equal(78_582.41, nvdax.CostToMoveUp2PctUsd!.Value, 2);
        Assert.Equal(13, nvdax.PoolCount);
        Assert.Equal(12, nvdax.CountedPoolCount);
        Assert.Equal(13, nvdax.Pools.Count);
        Assert.Equal("Raydium (CLMM)", nvdax.Pools[0].MarketName);
        Assert.Equal(nvdax.Pools.Max(p => p.Volume24hUsd), nvdax.Pools[0].Volume24hUsd);

        // No pool on Solana: stored as unknown, so the page shows "n/a" without asking again.
        TokenDepth ondo = Assert.Single(depths, d => d.Token!.Address == OndoNvdaMint);
        Assert.Null(ondo.CostToMoveUp2PctUsd);
        Assert.Null(ondo.CostToMoveDown2PctUsd);
        Assert.Equal(0, ondo.PoolCount);
        Assert.Empty(ondo.Pools);
    }

    [Fact]
    public async Task Fresh_depth_makes_no_call()
    {
        using DepthService service = NewService();
        await service.RefreshIfStaleAsync("nvidia");
        _pagesRequested.Clear();
        _time.Advance(TimeSpan.FromMinutes(59));

        Assert.False(await service.RefreshIfStaleAsync("nvidia"));
        Assert.Empty(_pagesRequested);
    }

    [Fact]
    public async Task Sync_disabled_makes_no_call_even_without_any_depth()
    {
        using DepthService service = NewService(syncEnabled: false);

        Assert.False(await service.RefreshIfStaleAsync("nvidia"));
        Assert.Empty(_pagesRequested);
        Assert.Empty(await service.GetAsync("nvidia"));
    }

    [Fact]
    public async Task Demo_plan_makes_no_call()
    {
        var demo = new FakeCoinGeckoClient { Plan = CoinGeckoPlan.Demo };
        await using ServiceProvider services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseSqlite(_database.Connection))
            .AddSingleton<ICoinGeckoClient>(demo)
            .BuildServiceProvider();
        using var service = new DepthService(
            services.GetRequiredService<IServiceScopeFactory>(), _time, Options.Create(new SyncOptions { Enabled = true }),
            Options.Create(new DepthOptions()), NullLogger<DepthService>.Instance);

        Assert.False(await service.RefreshIfStaleAsync("nvidia"));
        Assert.False(demo.Calls.ContainsKey("tickers"));
    }

    [Fact]
    public async Task An_rwa_under_the_liquidity_threshold_makes_no_call()
    {
        using DepthService service = NewService();

        Assert.False(await service.RefreshIfStaleAsync("thin"));
        Assert.Equal(DepthRefreshOutcome.Skipped, await service.RefreshAsync("thin"));
        Assert.Empty(_pagesRequested);
    }

    [Fact]
    public async Task Without_threshold_an_illiquid_rwa_is_fetched()
    {
        using DepthService service = NewService(minLiquidityUsd: 0);

        Assert.True(await service.RefreshIfStaleAsync("thin"));
        Assert.Equal(new List<int> { 1, 2 }, _pagesRequested);
    }

    [Fact]
    public async Task Command_line_refresh_calls_the_api_even_with_sync_disabled()
    {
        using DepthService service = NewService(syncEnabled: false);

        Assert.Equal(DepthRefreshOutcome.Refreshed, await service.RefreshAsync("nvidia"));
        Assert.Equal(3, (await service.GetAsync("nvidia")).Count);
        Assert.Equal(DepthRefreshOutcome.Fresh, await service.RefreshAsync("nvidia"));
    }

    [Fact]
    public async Task Liquid_rwas_are_judged_on_the_latest_snapshot_of_each_token()
    {
        using DepthService service = NewService();
        Assert.Equal(new List<string> { "nvidia" }, await service.GetLiquidRwaIdsAsync());

        using DepthService unfiltered = NewService(minLiquidityUsd: 0);
        Assert.Equal(new List<string> { "nvidia", "thin" }, await unfiltered.GetLiquidRwaIdsAsync());
    }

    [Fact]
    public async Task Stale_depth_is_replaced_not_duplicated()
    {
        using DepthService service = NewService();
        await service.RefreshIfStaleAsync("nvidia");
        _time.Advance(TimeSpan.FromMinutes(61));
        _pagesRequested.Clear();

        Assert.True(await service.RefreshIfStaleAsync("nvidia"));

        Assert.Equal(new List<int> { 1, 2 }, _pagesRequested);
        await using AppDbContext db = _database.NewContext();
        Assert.Equal(3, await db.TokenDepths.CountAsync());
        Assert.Equal(13 + 11, await db.TokenDepthPools.CountAsync());
        Assert.All(await db.TokenDepths.ToListAsync(), d => Assert.Equal(_time.Now.UtcDateTime, d.FetchedAtUtc));
    }

    [Fact]
    public async Task A_token_never_fetched_makes_the_rwa_stale()
    {
        using DepthService service = NewService();
        await service.RefreshIfStaleAsync("nvidia");
        await using (AppDbContext db = _database.NewContext())
        {
            db.Tokens.Add(NewToken("nvidia", Chains.Solana, "6yqHep7MGiy3tTkQv54BkjiATGdVszWZCp36j1VPCsF3"));
            await db.SaveChangesAsync();
        }

        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.True(await service.RefreshIfStaleAsync("nvidia"));
        Assert.Equal(4, (await service.GetAsync("nvidia")).Count);
    }

    [Fact]
    public async Task An_rwa_without_solana_token_makes_no_call()
    {
        using DepthService service = NewService();

        Assert.False(await service.RefreshIfStaleAsync("apple"));
        Assert.Empty(_pagesRequested);
    }

    [Fact]
    public async Task Concurrent_views_of_the_same_rwa_trigger_a_single_fetch()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<string, int, CancellationToken, Task<RwaTickersDto?>> served = _client.Tickers;
        _client.Tickers = async (rwaId, page, ct) =>
        {
            await release.Task;
            return await served(rwaId, page, ct);
        };
        using DepthService service = NewService();

        Task<bool> first = service.RefreshIfStaleAsync("nvidia");
        Task<bool> second = service.RefreshIfStaleAsync("nvidia");
        Task<bool> third = service.RefreshIfStaleAsync("nvidia");
        release.SetResult();
        bool[] outcomes = await Task.WhenAll(first, second, third);

        Assert.Equal(1, outcomes.Count(o => o));
        Assert.Equal(new List<int> { 1, 2 }, _pagesRequested);
    }

    [Fact]
    public async Task A_failure_keeps_the_previous_depth()
    {
        using DepthService service = NewService();
        await service.RefreshIfStaleAsync("nvidia");
        DateTime firstFetch = _time.Now.UtcDateTime;
        _time.Advance(TimeSpan.FromMinutes(61));
        _client.Tickers = (rwaId, page, ct) => throw new PlanRestrictedException("rwas/{id}/tickers", CoinGeckoPlan.Pro);

        Assert.False(await service.RefreshIfStaleAsync("nvidia"));

        IReadOnlyList<TokenDepth> depths = await service.GetAsync("nvidia");
        Assert.Equal(3, depths.Count);
        Assert.All(depths, d => Assert.Equal(firstFetch, d.FetchedAtUtc));
        TokenDepth nvdax = await service.GetForTokenAsync(await TokenIdAsync(NvdaxMint)) ?? throw new InvalidOperationException();
        Assert.Equal(13, nvdax.Pools.Count);
    }

    [Fact]
    public async Task After_a_failure_the_rwa_waits_for_the_backoff()
    {
        using DepthService service = NewService();
        Func<string, int, CancellationToken, Task<RwaTickersDto?>> served = _client.Tickers;
        _client.Tickers = (rwaId, page, ct) => throw new CoinGeckoException("CoinGecko 500 on 'rwas/nvidia/tickers'");

        Assert.False(await service.RefreshIfStaleAsync("nvidia"));
        _client.Tickers = served;
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.False(await service.RefreshIfStaleAsync("nvidia"));
        Assert.Empty(_pagesRequested);

        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.True(await service.RefreshIfStaleAsync("nvidia"));
    }

    [Fact]
    public async Task Token_depth_lists_its_pools_by_volume()
    {
        using DepthService service = NewService();
        await service.RefreshIfStaleAsync("nvidia");

        TokenDepth? backpack = await service.GetForTokenAsync(await TokenIdAsync(BackpackNvdaMint));

        Assert.NotNull(backpack);
        Assert.Equal(11, backpack.Pools.Count);
        List<double?> volumes = backpack.Pools.Select(p => p.Volume24hUsd).ToList();
        Assert.Equal(volumes.OrderByDescending(v => v).ToList(), volumes);
        TokenDepthPool flagged = Assert.Single(backpack.Pools, p => p.IsStale);
        Assert.True(flagged.IsAnomaly);
        Assert.Null(await service.GetForTokenAsync(-1));
    }
}
