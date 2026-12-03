using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// "How did it evolve?" — daily series for the dashboard tiles, completed UTC days only.
/// <list type="bullet">
/// <item>Value, token / RWA / issuer counts: from CoinGecko coin price and market cap history
/// (<c>/coins/{id}/market_chart</c>), valued with the current Solana supply (documented estimate).</item>
/// <item>Liquidity: from our own market snapshots (CoinGecko has no liquidity history).</item>
/// </list>
/// First run: <see cref="HistoryDays"/> days (≈ 1 call per coin). Then only the missing days; 0 call when up to date.
/// No extrapolation: see <see cref="DailySeries"/>.
/// </summary>
public sealed class HistorySyncJob : ISyncJob
{
    public const string JobName = "history";
    public const int HistoryDays = 90;

    private readonly ICoinGeckoClient _client;
    private readonly AppDbContext _db;
    private readonly IOptions<SyncOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<HistorySyncJob> _logger;

    public HistorySyncJob(
        ICoinGeckoClient client,
        AppDbContext db,
        IOptions<SyncOptions> options,
        TimeProvider time,
        ILogger<HistorySyncJob> logger)
    {
        _client = client;
        _db = db;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public string Name
    {
        get { return JobName; }
    }

    public TimeSpan Interval
    {
        get { return TimeSpan.FromHours(24); }
    }

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;
        DateOnly today = DateOnly.FromDateTime(now);
        DateOnly yesterday = today.AddDays(-1);
        DateTime cutoff = now.AddDays(-_options.Value.TokenStaleDays);

        // Anonymous type: "var" is required here.
        var tokens = await _db.Tokens.AsNoTracking()
            .Where(t => t.Chain == Chains.Solana && t.LastSeenAtUtc >= cutoff && t.CoinGeckoCoinId != null)
            .Select(t => new { t.Id, t.RwaId, t.IssuerId, CoinId = t.CoinGeckoCoinId! })
            .ToListAsync(ct).ConfigureAwait(false);
        if (tokens.Count == 0)
        {
            return SyncJobResult.NotReady("No Solana tokens yet: run the catalog job first.");
        }

        // Current Solana supply per token (latest market snapshot).
        Dictionary<int, double> supplies = await _db.TokenSnapshots.AsNoTracking()
            .Where(s => s.SolanaSupply != null)
            .GroupBy(s => s.TokenId)
            .Select(g => g.OrderByDescending(s => s.AtUtc).Select(s => new { s.TokenId, s.SolanaSupply }).First())
            .ToDictionaryAsync(x => x.TokenId, x => x.SolanaSupply!.Value, ct).ConfigureAwait(false);
        if (supplies.Count == 0)
        {
            return SyncJobResult.NotReady("No market snapshot yet: run the market job first.");
        }

        DateOnly? lastDay = await _db.DailyMetrics.Where(m => m.Key == MetricKeys.SolanaValue)
            .MaxAsync(m => (DateOnly?)m.Date, ct).ConfigureAwait(false);
        if (lastDay != null && lastDay.Value >= yesterday)
        {
            return new SyncJobResult(0, $"Up to date (last day {lastDay:yyyy-MM-dd}).");
        }

        // First run: the full history. Then only the missing days (at least 2, to recompute yesterday).
        int days = HistoryDays;
        if (lastDay != null)
        {
            days = Math.Clamp(yesterday.DayNumber - lastDay.Value.DayNumber + 1, 2, HistoryDays);
        }

        DateOnly rangeStart = today.AddDays(-days);

        // 1. Price and market cap history per coin
        var charts = new Dictionary<string, CoinHistory>(StringComparer.Ordinal);
        var failedCoins = new HashSet<string>(StringComparer.Ordinal);
        foreach (string coinId in tokens.Select(t => t.CoinId).Distinct(StringComparer.Ordinal))
        {
            try
            {
                MarketChartDto? chart = await _client.GetCoinMarketChartAsync(coinId, days, ct).ConfigureAwait(false);
                if (chart == null)
                {
                    continue; // unknown coin: no history, not expected
                }

                charts[coinId] = new CoinHistory(
                    DailySeries.DailyCloses(DailySeries.FromUnixMs(chart.Prices), today),
                    DailySeries.DailyCloses(DailySeries.FromUnixMs(chart.MarketCaps), today));
            }
            catch (CoinGeckoException ex)
            {
                failedCoins.Add(coinId);
                _logger.LogWarning("History: chart for {Coin} failed: {Error}", coinId, ex.Message);
            }
        }

        if (charts.Count == 0)
        {
            throw new CoinGeckoException($"History: no chart could be fetched ({failedCoins.Count} failures).");
        }

        // 2. Per-token daily values. A token whose chart failed is "expected but missing" over the whole range,
        //    so the coverage rule drops affected days instead of publishing an underestimated total.
        var valueSeries = new List<TokenDailySeries>();
        var presence = new List<TokenPresence>();
        foreach (var token in tokens)
        {
            if (failedCoins.Contains(token.CoinId))
            {
                var missing = new TokenDailySeries(new Dictionary<DateOnly, double>(), rangeStart, yesterday);
                valueSeries.Add(missing);
                presence.Add(new TokenPresence(missing, token.RwaId, token.IssuerId));
                continue;
            }

            if (!charts.TryGetValue(token.CoinId, out CoinHistory? chart) || chart.Prices.Count == 0)
            {
                continue;
            }

            // Presence series: 1 on each day the coin has a price.
            Dictionary<DateOnly, double> presentDays = chart.Prices.ToDictionary(kv => kv.Key, kv => 1.0);
            presence.Add(new TokenPresence(new TokenDailySeries(presentDays), token.RwaId, token.IssuerId));

            if (!supplies.TryGetValue(token.Id, out double supply))
            {
                continue;
            }

            var values = new Dictionary<DateOnly, double>();
            foreach (KeyValuePair<DateOnly, double> point in chart.Prices)
            {
                DateOnly day = point.Key;
                double? cap = null;
                if (chart.Caps.TryGetValue(day, out double capValue))
                {
                    cap = capValue;
                }

                var input = new ValuationInput(
                    SolanaSupply: supply, OnchainPriceUsd: null, LiquidityUsd: null,
                    CoinPriceUsd: point.Value, CoinMarketCapUsd: cap, RwaPriceUsd: null);
                ValuationResult valuation = ValuationService.Value(input);
                if (valuation.TrustedValueUsd != null)
                {
                    values[day] = valuation.TrustedValueUsd.Value;
                }
            }

            valueSeries.Add(new TokenDailySeries(values));
        }

        // 3. Aggregates (only days with enough coverage), within the requested range.
        var rows = new List<DailyMetric>();

        foreach (KeyValuePair<DateOnly, DailyAggregate> entry in DailySeries.Sum(valueSeries))
        {
            AddIfInRange(rows, rangeStart, yesterday, MetricKeys.SolanaValue, entry.Key, entry.Value.Sum);
        }

        foreach (KeyValuePair<DateOnly, DailyAggregate> entry in DailySeries.Sum(presence.Select(p => p.Series)))
        {
            DateOnly day = entry.Key;
            List<TokenPresence> present = presence.Where(p => p.Series.Values.ContainsKey(day)).ToList();
            int rwaCount = present.Select(p => p.RwaId).Distinct(StringComparer.Ordinal).Count();
            int issuerCount = present.Select(p => p.IssuerId).OfType<string>().Distinct(StringComparer.Ordinal).Count();

            AddIfInRange(rows, rangeStart, yesterday, MetricKeys.SolanaTokens, day, entry.Value.Count);
            AddIfInRange(rows, rangeStart, yesterday, MetricKeys.SolanaRwas, day, rwaCount);
            AddIfInRange(rows, rangeStart, yesterday, MetricKeys.SolanaIssuers, day, issuerCount);
        }

        // Liquidity: daily close of our own snapshots.
        DateTime rangeStartUtc = rangeStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        DateTime todayUtc = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        // Anonymous type: "var" is required here.
        var liquidityPoints = await _db.TokenSnapshots.AsNoTracking()
            .Where(s => s.AtUtc >= rangeStartUtc && s.AtUtc < todayUtc && s.LiquidityUsd != null)
            .Select(s => new { s.TokenId, s.AtUtc, Liquidity = s.LiquidityUsd!.Value })
            .ToListAsync(ct).ConfigureAwait(false);
        IEnumerable<TokenDailySeries> liquiditySeries = liquidityPoints
            .GroupBy(p => p.TokenId)
            .Select(g => new TokenDailySeries(DailySeries.DailyCloses(g.Select(p => (p.AtUtc, p.Liquidity)), today)));
        foreach (KeyValuePair<DateOnly, DailyAggregate> entry in DailySeries.Sum(liquiditySeries))
        {
            AddIfInRange(rows, rangeStart, yesterday, MetricKeys.SolanaLiquidity, entry.Key, entry.Value.Sum);
        }

        // 4. Upsert: replace the rows of the recomputed (day, key) pairs.
        HashSet<(DateOnly Date, string Key)> keys = rows.Select(r => (r.Date, r.Key)).ToHashSet();
        List<DailyMetric> existing = await _db.DailyMetrics
            .Where(m => m.Date >= rangeStart && m.Date <= yesterday)
            .ToListAsync(ct).ConfigureAwait(false);
        _db.DailyMetrics.RemoveRange(existing.Where(m => keys.Contains((m.Date, m.Key))));
        _db.DailyMetrics.AddRange(rows);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        int publishedDays = rows.Where(r => r.Key == MetricKeys.SolanaValue).Select(r => r.Date).Distinct().Count();
        return new SyncJobResult(rows.Count,
            $"{days} days requested for {charts.Count} coins ({failedCoins.Count} failed); {publishedDays} value days published, others skipped for coverage.");
    }

    private static void AddIfInRange(List<DailyMetric> rows, DateOnly from, DateOnly to, string key, DateOnly day, double value)
    {
        if (day >= from && day <= to)
        {
            rows.Add(new DailyMetric { Date = day, Key = key, Value = value });
        }
    }

    /// <summary>Daily closes of one coin: price and global market cap.</summary>
    private sealed record CoinHistory(SortedDictionary<DateOnly, double> Prices, SortedDictionary<DateOnly, double> Caps);

    /// <summary>Days on which a token existed, with its RWA and issuer (for the counts).</summary>
    private sealed record TokenPresence(TokenDailySeries Series, string RwaId, string? IssuerId);
}
