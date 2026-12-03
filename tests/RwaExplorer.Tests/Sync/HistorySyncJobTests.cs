using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

public sealed class HistorySyncJobTests : IAsyncLifetime
{
    private readonly ManualTimeProvider _time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeCoinGeckoClient _client = new FakeCoinGeckoClient();
    private TestDatabase _database = null!;

    private DateOnly Today
    {
        get { return DateOnly.FromDateTime(_time.Now.UtcDateTime); }
    }

    public async Task InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        // Constant $100 price and a huge global market cap (no capping) for every coin.
        _client.Charts = (coinId, days) => FakeCoinGeckoClient.HourlyChart(_time.Now.UtcDateTime, days, price: 100, marketCap: 1e12);
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Not_ready_without_catalog()
    {
        SyncJobResult result = await RunHistoryAsync();

        Assert.False(result.Completed);
        Assert.Empty(_client.ChartCalls);
    }

    [Fact]
    public async Task First_run_loads_90_completed_days_and_excludes_today()
    {
        await FillCatalogAndMarketAsync();

        await RunHistoryAsync();

        Assert.NotEmpty(_client.ChartCalls);
        Assert.All(_client.ChartCalls, c => Assert.Equal(HistorySyncJob.HistoryDays, c.Days));

        List<(DateOnly Date, double Value)> value = await SeriesAsync(MetricKeys.SolanaValue);
        (DateOnly Date, double Value) lastValue = value[value.Count - 1];
        Assert.Equal(Today.AddDays(-1), lastValue.Date);          // yesterday is the last point
        Assert.DoesNotContain(value, v => v.Date >= Today);      // today is incomplete
        Assert.True(value.Count >= 89);
        Assert.All(value, v => Assert.True(v.Value > 0));        // never a filler zero

        await using AppDbContext db = _database.NewContext();
        double expectedValue = await db.TokenSnapshots.SumAsync(s => s.SolanaSupply!.Value) * 100; // supply × $100
        Assert.Equal(expectedValue, lastValue.Value, 3);

        List<(DateOnly Date, double Value)> tokens = await SeriesAsync(MetricKeys.SolanaTokens);
        Assert.Equal(await db.Tokens.CountAsync(), tokens[tokens.Count - 1].Value);

        List<(DateOnly Date, double Value)> rwas = await SeriesAsync(MetricKeys.SolanaRwas);
        Assert.Equal(2, rwas[rwas.Count - 1].Value); // gold + nvidia
    }

    [Fact]
    public async Task Rerun_the_same_day_is_free()
    {
        await FillCatalogAndMarketAsync();
        await RunHistoryAsync();
        _client.ChartCalls.Clear();

        SyncJobResult result = await RunHistoryAsync();

        Assert.Empty(_client.ChartCalls);
        Assert.Contains("Up to date", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Next_day_only_fetches_the_missing_days_and_adds_liquidity_from_snapshots()
    {
        await FillCatalogAndMarketAsync();
        await RunHistoryAsync();
        int before = (await SeriesAsync(MetricKeys.SolanaValue)).Count;
        _client.ChartCalls.Clear();

        _time.Advance(TimeSpan.FromDays(1)); // the market snapshot taken "yesterday" is now a completed day
        await RunHistoryAsync();

        Assert.All(_client.ChartCalls, c => Assert.Equal(2, c.Days));
        List<(DateOnly Date, double Value)> value = await SeriesAsync(MetricKeys.SolanaValue);
        Assert.Equal(Today.AddDays(-1), value[value.Count - 1].Date);
        Assert.Equal(value.Count, value.Select(v => v.Date).Distinct().Count()); // no duplicate day
        Assert.True(value.Count >= before);

        List<(DateOnly Date, double Value)> liquidity = await SeriesAsync(MetricKeys.SolanaLiquidity);
        Assert.Equal(new[] { Today.AddDays(-1) }, liquidity.Select(l => l.Date));
        Assert.True(liquidity[0].Value > 0);
    }

    [Fact]
    public async Task Failed_charts_make_affected_days_disappear_instead_of_underestimating()
    {
        await FillCatalogAndMarketAsync();
        await using (AppDbContext db = _database.NewContext())
        {
            List<string> coins = await db.Tokens.Select(t => t.CoinGeckoCoinId!).Distinct().ToListAsync();
            foreach (string coin in coins.Skip(1))
            {
                _client.FailingCharts.Add(coin); // only one coin answers
            }
        }

        SyncJobResult result = await RunHistoryAsync();

        Assert.Empty(await SeriesAsync(MetricKeys.SolanaValue));
        Assert.Contains("failed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task All_charts_failing_is_a_job_failure()
    {
        await FillCatalogAndMarketAsync();
        _client.Charts = (coinId, days) => throw new CoinGeckoException("down");

        await Assert.ThrowsAsync<CoinGeckoException>(RunHistoryAsync);
    }

    private async Task FillCatalogAndMarketAsync()
    {
        await using (AppDbContext db = _database.NewContext())
        {
            var catalog = new CatalogSyncJob(_client, db, Options.Create(new SyncOptions()), _time, NullLogger<CatalogSyncJob>.Instance);
            await catalog.RunAsync(default);
        }

        await using (AppDbContext db = _database.NewContext())
        {
            var market = new MarketSyncJob(_client, db, Options.Create(new SyncOptions()),
                Options.Create(new CoinGeckoOptions { Plan = CoinGeckoPlan.Pro }), _time, NullLogger<MarketSyncJob>.Instance);
            await market.RunAsync(default);
        }
    }

    private async Task<SyncJobResult> RunHistoryAsync()
    {
        await using AppDbContext db = _database.NewContext();
        var history = new HistorySyncJob(_client, db, Options.Create(new SyncOptions()), _time, NullLogger<HistorySyncJob>.Instance);
        return await history.RunAsync(default);
    }

    private async Task<List<(DateOnly Date, double Value)>> SeriesAsync(string key)
    {
        await using AppDbContext db = _database.NewContext();
        List<DailyMetric> metrics = await db.DailyMetrics.Where(m => m.Key == key).OrderBy(m => m.Date).ToListAsync();
        return metrics.Select(m => (m.Date, m.Value)).ToList();
    }
}
