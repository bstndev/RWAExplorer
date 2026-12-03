using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

/// <summary>Catalog and market jobs against the real POC payloads (gold, nvidia) and a real SQLite database.</summary>
public sealed class SyncJobsTests : IAsyncLifetime
{
    private const string PaxgMint = "5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW";
    private const string NvdaxMint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";
    private const string TslaxMint = "XsDoVfqeBukxuZHWhdvWHBhgEHjGNst4MLodqsJHzoB";
    private const string GhostMint = "Ghost1111111111111111111111111111111111111";

    private readonly ManualTimeProvider _time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeCoinGeckoClient _client = new FakeCoinGeckoClient();
    private TestDatabase _database = null!;

    public async Task InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
    }

    private async Task<SyncJobResult> RunCatalogAsync(SyncOptions? options = null)
    {
        await using AppDbContext db = _database.NewContext();
        var job = new CatalogSyncJob(_client, db, Options.Create(options ?? new SyncOptions()), _time, NullLogger<CatalogSyncJob>.Instance);
        return await job.RunAsync(default);
    }

    private async Task<SyncJobResult> RunMarketAsync()
    {
        await using AppDbContext db = _database.NewContext();
        var job = new MarketSyncJob(_client, db, Options.Create(new SyncOptions()),
            Options.Create(new CoinGeckoOptions { Plan = CoinGeckoPlan.Pro }), _time, NullLogger<MarketSyncJob>.Instance);
        return await job.RunAsync(default);
    }

    // ───────────── Catalog ─────────────

    [Fact]
    public async Task Catalog_stores_only_solana_tokens_with_their_issuer()
    {
        SyncJobResult result = await RunCatalogAsync();

        await using AppDbContext db = _database.NewContext();
        List<Token> tokens = await db.Tokens.ToListAsync();
        Assert.NotEmpty(tokens);
        Assert.All(tokens, t => Assert.Equal(Chains.Solana, t.Chain));
        Assert.Equal(tokens.Count, result.ItemCount);

        Token nvdax = Assert.Single(tokens, t => t.Address == NvdaxMint);
        Assert.Equal("nvidia", nvdax.RwaId);
        Assert.Equal("xstocks-ecosystem", nvdax.IssuerId);
        Assert.Equal("nvidia-xstock", nvdax.CoinGeckoCoinId);

        Assert.Contains(tokens, t => t.Address == PaxgMint && t.RwaId == "gold");
        Assert.True(tokens.Count(t => t.RwaId == "gold") >= 2, "gold has several Solana issuers");
    }

    [Fact]
    public async Task Catalog_skips_rwas_without_solana_tokens_or_details()
    {
        await RunCatalogAsync();

        await using AppDbContext db = _database.NewContext();
        // Only the two RWAs with fixtures (and Solana tokens) are stored; the other markets returned no detail.
        List<string> rwaIds = await db.Rwas.OrderBy(r => r.Id).Select(r => r.Id).ToListAsync();
        Assert.Equal(new List<string> { "gold", "nvidia" }, rwaIds);
        Assert.Equal("commodity", (await db.Rwas.FindAsync("gold"))!.AssetType);
    }

    [Fact]
    public async Task Catalog_is_idempotent_and_tracks_first_and_last_seen()
    {
        await RunCatalogAsync();
        DateTime firstRun = _time.Now.UtcDateTime;
        _time.Advance(TimeSpan.FromDays(1));
        await RunCatalogAsync();

        await using AppDbContext db = _database.NewContext();
        List<Token> tokens = await db.Tokens.ToListAsync();
        Assert.Equal(tokens.Count, tokens.Select(t => t.Address).Distinct().Count());
        Assert.All(tokens, t => Assert.Equal(firstRun, t.FirstSeenAtUtc));
        Assert.All(tokens, t => Assert.Equal(_time.Now.UtcDateTime, t.LastSeenAtUtc));
    }

    [Fact]
    public async Task Catalog_detail_budget_limits_rwa_calls_and_the_rest_waits_for_the_next_run()
    {
        await RunCatalogAsync(new SyncOptions { CatalogMaxRwas = 1 });

        Assert.Equal(1, _client.Calls["detail"]);
        await using (AppDbContext db = _database.NewContext())
        {
            Assert.Equal(1, await db.Rwas.CountAsync());
        }

        _time.Advance(TimeSpan.FromDays(1));
        await RunCatalogAsync(new SyncOptions { CatalogMaxRwas = 1 });

        await using AppDbContext after = _database.NewContext();
        List<string> rwaIds = await after.Rwas.OrderBy(r => r.Id).Select(r => r.Id).ToListAsync();
        Assert.Equal(new List<string> { "gold", "nvidia" }, rwaIds);
    }

    [Fact]
    public async Task Demo_plan_details_at_most_50_rwas_by_default()
    {
        var demo = new FakeCoinGeckoClient { Plan = CoinGeckoPlan.Demo };
        for (int i = 0; i < 80; i++)
        {
            demo.Markets.Add(new RwaMarketDto($"extra-{i}", "x", "X", "stock", null, null));
        }

        // A new mint whose RWA is none of the 100 candidates: the first-run scan stops at the budget.
        demo.ExtraIssuerTokens["xstocks-ecosystem"] = new List<RwaIssuerTokenDto> { GhostToken() };

        await using AppDbContext db = _database.NewContext();
        await new CatalogSyncJob(demo, db, Options.Create(new SyncOptions()), _time, NullLogger<CatalogSyncJob>.Instance).RunAsync(default);

        Assert.Equal(CatalogSyncJob.DemoMaxRwas, demo.Calls["detail"]);
    }

    [Fact]
    public async Task Catalog_fails_when_too_many_details_fail_but_keeps_what_it_got()
    {
        foreach (RwaMarketDto m in _client.Markets.Where(m => m.Id != "gold"))
        {
            _client.FailingRwaIds.Add(m.Id);
        }

        await Assert.ThrowsAsync<CoinGeckoException>(() => RunCatalogAsync());

        await using AppDbContext db = _database.NewContext();
        Assert.True(await db.Tokens.AnyAsync(t => t.RwaId == "gold"));
    }

    [Fact]
    public async Task Catalog_reads_every_issuer_and_details_no_rwa_once_all_mints_are_known()
    {
        await RunCatalogAsync();
        _client.Calls.Clear();
        _time.Advance(TimeSpan.FromDays(1));

        SyncJobResult result = await RunCatalogAsync();

        Assert.False(_client.Calls.ContainsKey("detail"));
        Assert.False(_client.Calls.ContainsKey("list"));
        Assert.Equal(34, _client.Calls["issuer"]);
        Assert.Contains("(0 new)", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_mint_details_only_its_most_likely_rwa()
    {
        await RunCatalogAsync();
        _client.Calls.Clear();

        // xStocks lists a new Tesla token: Tesla matches its name and has no xStocks token yet.
        AddTeslaXstock();
        _time.Advance(TimeSpan.FromDays(1));

        await RunCatalogAsync();

        Assert.Equal(1, _client.Calls["detail"]);
        await using AppDbContext db = _database.NewContext();
        Token tslax = await db.Tokens.SingleAsync(t => t.Address == TslaxMint);
        Assert.Equal("tesla", tslax.RwaId);
        Assert.Equal("xstocks-ecosystem", tslax.IssuerId);
        Assert.Equal(_time.Now.UtcDateTime, tslax.FirstSeenAtUtc);
    }

    [Fact]
    public async Task Mint_without_a_known_rwa_is_not_stored_and_is_reported()
    {
        _client.ExtraIssuerTokens["paxos-ecosystem"] = new List<RwaIssuerTokenDto> { GhostToken() };

        SyncJobResult result = await RunCatalogAsync();

        await using AppDbContext db = _database.NewContext();
        Assert.False(await db.Tokens.AnyAsync(t => t.Address == GhostMint));
        Assert.True(await db.Tokens.AnyAsync(t => t.Address == PaxgMint));
        Assert.Contains("1 new mints without RWA yet", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Catalog_fails_when_too_many_issuers_fail()
    {
        List<RwaIssuerDto> issuers = Fixtures.Deserialize<List<RwaIssuerDto>>("rwas-issuers-list.json");
        foreach (RwaIssuerDto issuer in issuers.Take(10))
        {
            _client.FailingIssuers.Add(issuer.Id);
        }

        await Assert.ThrowsAsync<CoinGeckoException>(() => RunCatalogAsync());
    }

    [Fact]
    public async Task Rwa_without_market_data_is_found_in_the_rwa_list()
    {
        await RunCatalogAsync();
        _client.Calls.Clear();
        AddTeslaXstock();
        _client.Markets.RemoveAll(m => m.Id == "tesla");
        _client.ListItems.Add(new RwaListItemDto("tesla", "tsla", "Tesla", "stock"));
        _time.Advance(TimeSpan.FromDays(1));

        await RunCatalogAsync();

        Assert.Equal(1, _client.Calls["detail"]);
        await using AppDbContext db = _database.NewContext();
        Assert.Equal("tesla", (await db.Tokens.SingleAsync(t => t.Address == TslaxMint)).RwaId);
    }

    [Fact]
    public async Task Later_runs_never_scan_blindly_for_a_mint_whose_name_matches_no_rwa()
    {
        await RunCatalogAsync();
        _client.Calls.Clear();
        _client.ExtraIssuerTokens["paxos-ecosystem"] = new List<RwaIssuerTokenDto> { GhostToken() };
        _time.Advance(TimeSpan.FromDays(1));

        SyncJobResult result = await RunCatalogAsync();

        Assert.False(_client.Calls.ContainsKey("detail"));
        Assert.Contains("1 new mints without RWA yet", result.Message, StringComparison.Ordinal);
    }

    private void AddTeslaXstock()
    {
        var teslaToken = new RwaTokenDto("tesla-xstock", "tslax", "Tesla xStock",
            new Dictionary<string, string?> { ["solana"] = TslaxMint },
            new IssuerDetailsDto("xstocks-ecosystem", "xStocks"));
        _client.Details["tesla"] = new RwaDetailDto("tesla", "tsla", "Tesla", "stock", null, new List<RwaTokenDto> { teslaToken });
    }

    private static RwaIssuerTokenDto GhostToken()
    {
        return new RwaIssuerTokenDto("ghost-token", "ghost", "Ghost", new Dictionary<string, string?> { ["solana"] = GhostMint });
    }

    // ───────────── Market ─────────────

    [Fact]
    public async Task Market_is_not_ready_before_the_catalog()
    {
        SyncJobResult result = await RunMarketAsync();

        Assert.False(result.Completed);
        Assert.False(_client.Calls.ContainsKey("onchain"));
    }

    [Fact]
    public async Task Market_values_and_classifies_tokens()
    {
        await RunCatalogAsync();

        SyncJobResult result = await RunMarketAsync();

        await using AppDbContext db = _database.NewContext();
        List<TokenSnapshot> snapshots = await db.TokenSnapshots.Include(s => s.Token).ToListAsync();
        Assert.Equal(snapshots.Count, result.ItemCount);

        TokenSnapshot paxg = Assert.Single(snapshots, s => s.Token!.Address == PaxgMint);
        Assert.Equal(ReferencePriceSource.Coin, paxg.ReferencePriceSource);
        Assert.Equal(ValueStatus.Ok, paxg.ValueStatus);
        Assert.InRange(paxg.SolanaValueUsd!.Value, 18_000_000, 19_000_000); // not the $1.67B global market cap
        Assert.Equal(LiquidityClass.Thin, paxg.LiquidityClass);              // deep pool but < 2 % of value
        Assert.False(paxg.PriceAnomaly);
        Assert.Equal(_time.Now.UtcDateTime, paxg.AtUtc);
    }

    [Fact]
    public async Task Market_never_writes_a_snapshot_without_onchain_data()
    {
        await RunCatalogAsync();
        _client.MissingOnchain.Add(PaxgMint);

        SyncJobResult result = await RunMarketAsync();

        await using AppDbContext db = _database.NewContext();
        Assert.False(await db.TokenSnapshots.AnyAsync(s => s.Token!.Address == PaxgMint));
        Assert.True(await db.TokenSnapshots.AnyAsync(s => s.Token!.Address == NvdaxMint));
        Assert.Contains("tokens without onchain data", result.Message, StringComparison.Ordinal);
        Assert.False(await db.TokenSnapshots.AnyAsync(s => s.LiquidityUsd == null && s.SolanaSupply == null));
    }

    [Fact]
    public async Task Market_fails_when_no_onchain_data_at_all()
    {
        await RunCatalogAsync();
        _client.FailOnchain = true;

        await Assert.ThrowsAsync<CoinGeckoException>(RunMarketAsync);

        await using AppDbContext db = _database.NewContext();
        Assert.Equal(0, await db.TokenSnapshots.CountAsync());
    }

    [Fact]
    public async Task Market_ignores_stale_tokens()
    {
        await RunCatalogAsync();
        _time.Advance(TimeSpan.FromDays(8)); // catalog not refreshed for more than TokenStaleDays

        SyncJobResult result = await RunMarketAsync();

        Assert.False(result.Completed);
    }
}
