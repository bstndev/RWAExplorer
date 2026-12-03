using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

public sealed class HistorySyncJobTests : IAsyncLifetime
{
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeCoinGeckoClient _client = new();
    private TestDatabase _database = null!;

    private DateOnly Today => DateOnly.FromDateTime(_time.Now.UtcDateTime);

    public async Task InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        // Constant $100 price and a huge global market cap (no capping) for every coin.
        _client.Charts = (_, days) => FakeCoinGeckoClient.HourlyChart(_time.Now.UtcDateTime, days, price: 100, marketCap: 1e12);
    }

    public async Task DisposeAsync() => await _database.DisposeAsync();

    private async Task FillCatalogAndMarketAsync()
    {
        await using (var db = _database.NewContext())
        {
            await new CatalogSyncJob(_client, db, Options.Create(new SyncOptions()), _time, NullLogger<CatalogSyncJob>.Instance).RunAsync(default);
        }

        await using (var db = _database.NewContext())
        {
            await new MarketSyncJob(_client, db, Options.Create(new SyncOptions()),
                Options.Create(new CoinGeckoOptions { Plan = CoinGeckoPlan.Pro }), _time, NullLogger<MarketSyncJob>.Instance).RunAsync(default);
        }
    }

    private async Task<SyncJobResult> RunHistoryAsync()
    {
        await using var db = _database.NewContext();
        return await new HistorySyncJob(_client, db, Options.Create(new SyncOptions()), _time, NullLogger<HistorySyncJob>.Instance).RunAsync(default);
    }

    private async Task<List<(DateOnly Date, double Value)>> SeriesAsync(string key)
    {
        await using var db = _database.NewContext();
        return (await db.DailyMetrics.Where(m => m.Key == key).OrderBy(m => m.Date).ToListAsync())
            .Select(m => (m.Date, m.Value)).ToList();
    }

    [Fact]
    public async Task Not_ready_without_catalog()
    {
        Assert.False((await RunHistoryAsync()).Completed);
        Assert.Empty(_client.ChartCalls);
    }

    [Fact]
    public async Task First_run_loads_90_completed_days_and_excludes_today()
    {
        await FillCatalogAndMarketAsync();

        await RunHistoryAsync();

        Assert.NotEmpty(_client.ChartCalls);
        Assert.All(_client.ChartCalls, c => Assert.Equal(HistorySyncJob.HistoryDays, c.Days));

        var value = await SeriesAsync(MetricKeys.SolanaValue);
        Assert.Equal(Today.AddDays(-1), value[^1].Date);          // yesterday is the last point
        Assert.DoesNotContain(value, v => v.Date >= Today);      // today is incomplete
        Assert.True(value.Count >= 89);
        Assert.All(value, v => Assert.True(v.Value > 0));        // never a filler zero

        await using var db = _database.NewContext();
        var expectedValue = await db.TokenSnapshots.SumAsync(s => s.SolanaSupply!.Value) * 100; // supply × $100
        Assert.Equal(expectedValue, value[^1].Value, 3);

        var tokens = await SeriesAsync(MetricKeys.SolanaTokens);
        Assert.Equal(await db.Tokens.CountAsync(), tokens[^1].Value);
        Assert.Equal(2, (await SeriesAsync(MetricKeys.SolanaRwas))[^1].Value); // gold + nvidia
    }

    [Fact]
    public async Task Rerun_the_same_day_is_free()
    {
        await FillCatalogAndMarketAsync();
        await RunHistoryAsync();
        _client.ChartCalls.Clear();

        var result = await RunHistoryAsync();

        Assert.Empty(_client.ChartCalls);
        Assert.Contains("Up to date", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Next_day_only_fetches_the_missing_days_and_adds_liquidity_from_snapshots()
    {
        await FillCatalogAndMarketAsync();
        await RunHistoryAsync();
        var before = (await SeriesAsync(MetricKeys.SolanaValue)).Count;
        _client.ChartCalls.Clear();

        _time.Advance(TimeSpan.FromDays(1)); // the market snapshot taken "yesterday" is now a completed day
        await RunHistoryAsync();

        Assert.All(_client.ChartCalls, c => Assert.Equal(2, c.Days));
        var value = await SeriesAsync(MetricKeys.SolanaValue);
        Assert.Equal(Today.AddDays(-1), value[^1].Date);
        Assert.Equal(value.Count, value.Select(v => v.Date).Distinct().Count()); // no duplicate day
        Assert.True(value.Count >= before);

        var liquidity = await SeriesAsync(MetricKeys.SolanaLiquidity);
        Assert.Equal([Today.AddDays(-1)], liquidity.Select(l => l.Date));
        Assert.True(liquidity[0].Value > 0);
    }

    [Fact]
    public async Task Failed_charts_make_affected_days_disappear_instead_of_underestimating()
    {
        await FillCatalogAndMarketAsync();
        await using (var db = _database.NewContext())
        {
            var coins = await db.Tokens.Select(t => t.CoinGeckoCoinId!).Distinct().ToListAsync();
            foreach (var coin in coins.Skip(1))
            {
                _client.FailingCharts.Add(coin); // only one coin answers
            }
        }

        var result = await RunHistoryAsync();

        Assert.Empty(await SeriesAsync(MetricKeys.SolanaValue));
        Assert.Contains("failed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task All_charts_failing_is_a_job_failure()
    {
        await FillCatalogAndMarketAsync();
        _client.Charts = (coin, _) => throw new CoinGeckoException("down");

        await Assert.ThrowsAsync<CoinGeckoException>(RunHistoryAsync);
    }
}
