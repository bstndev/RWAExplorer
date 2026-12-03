using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// "How did it evolve?" — daily series for the dashboard tiles (T5.1/T5.2), completed UTC days only.
/// <list type="bullet">
/// <item>Value, token / RWA / issuer counts: from CoinGecko coin price and market cap history
/// (<c>/coins/{id}/market_chart</c>), valued with the current Solana supply (documented estimate).</item>
/// <item>Liquidity: from our own market snapshots (CoinGecko has no liquidity history).</item>
/// </list>
/// First run: <see cref="HistoryDays"/> days (≈ 1 call per coin). Then only the missing days; 0 call when up to date.
/// No extrapolation: see <see cref="DailySeries"/>.
/// </summary>
public sealed class HistorySyncJob(
    ICoinGeckoClient client,
    AppDbContext db,
    IOptions<SyncOptions> options,
    TimeProvider time,
    ILogger<HistorySyncJob> logger) : ISyncJob
{
    public const string JobName = "history";
    public const int HistoryDays = 90;

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromHours(24);

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var yesterday = today.AddDays(-1);
        var cutoff = now.AddDays(-options.Value.TokenStaleDays);

        var tokens = await db.Tokens.AsNoTracking()
            .Where(t => t.Chain == Chains.Solana && t.LastSeenAtUtc >= cutoff && t.CoinGeckoCoinId != null)
            .Select(t => new { t.Id, t.RwaId, t.IssuerId, CoinId = t.CoinGeckoCoinId! })
            .ToListAsync(ct).ConfigureAwait(false);
        if (tokens.Count == 0)
        {
            return SyncJobResult.NotReady("No Solana tokens yet: run the catalog job first.");
        }

        // Current Solana supply per token (latest market snapshot).
        var supplies = await db.TokenSnapshots.AsNoTracking()
            .Where(s => s.SolanaSupply != null)
            .GroupBy(s => s.TokenId)
            .Select(g => g.OrderByDescending(s => s.AtUtc).Select(s => new { s.TokenId, s.SolanaSupply }).First())
            .ToDictionaryAsync(x => x.TokenId, x => x.SolanaSupply!.Value, ct).ConfigureAwait(false);
        if (supplies.Count == 0)
        {
            return SyncJobResult.NotReady("No market snapshot yet: run the market job first.");
        }

        var lastDay = await db.DailyMetrics.Where(m => m.Key == MetricKeys.SolanaValue)
            .MaxAsync(m => (DateOnly?)m.Date, ct).ConfigureAwait(false);
        if (lastDay >= yesterday)
        {
            return new SyncJobResult(0, $"Up to date (last day {lastDay:yyyy-MM-dd}).");
        }

        var days = lastDay is null ? HistoryDays : Math.Clamp(yesterday.DayNumber - lastDay.Value.DayNumber + 1, 2, HistoryDays);
        var rangeStart = today.AddDays(-days);

        // 1. Price and market cap history per coin
        var charts = new Dictionary<string, (SortedDictionary<DateOnly, double> Prices, SortedDictionary<DateOnly, double> Caps)>(StringComparer.Ordinal);
        var failedCoins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var coinId in tokens.Select(t => t.CoinId).Distinct(StringComparer.Ordinal))
        {
            try
            {
                var chart = await client.GetCoinMarketChartAsync(coinId, days, ct).ConfigureAwait(false);
                if (chart is null)
                {
                    continue; // unknown coin: no history, not expected
                }

                charts[coinId] = (
                    DailySeries.DailyCloses(DailySeries.FromUnixMs(chart.Prices), today),
                    DailySeries.DailyCloses(DailySeries.FromUnixMs(chart.MarketCaps), today));
            }
            catch (CoinGeckoException ex)
            {
                failedCoins.Add(coinId);
                logger.LogWarning("History: chart for {Coin} failed: {Error}", coinId, ex.Message);
            }
        }

        if (charts.Count == 0)
        {
            throw new CoinGeckoException($"History: no chart could be fetched ({failedCoins.Count} failures).");
        }

        // 2. Per-token daily values. A token whose chart failed is "expected but missing" over the whole range,
        //    so the coverage rule drops affected days instead of publishing an underestimated total.
        var valueSeries = new List<TokenDailySeries>();
        var presence = new List<(TokenDailySeries Series, string RwaId, string? IssuerId)>();
        foreach (var token in tokens)
        {
            if (failedCoins.Contains(token.CoinId))
            {
                var missing = new TokenDailySeries(new Dictionary<DateOnly, double>(), rangeStart, yesterday);
                valueSeries.Add(missing);
                presence.Add((missing, token.RwaId, token.IssuerId));
                continue;
            }

            if (!charts.TryGetValue(token.CoinId, out var chart) || chart.Prices.Count == 0)
            {
                continue;
            }

            presence.Add((new TokenDailySeries(chart.Prices.ToDictionary(kv => kv.Key, _ => 1.0)), token.RwaId, token.IssuerId));

            if (!supplies.TryGetValue(token.Id, out var supply))
            {
                continue;
            }

            var values = new Dictionary<DateOnly, double>();
            foreach (var (day, price) in chart.Prices)
            {
                var valuation = ValuationService.Value(new ValuationInput(
                    SolanaSupply: supply, OnchainPriceUsd: null, LiquidityUsd: null,
                    CoinPriceUsd: price, CoinMarketCapUsd: chart.Caps.TryGetValue(day, out var cap) ? cap : null, RwaPriceUsd: null));
                if (valuation.TrustedValueUsd is { } value)
                {
                    values[day] = value;
                }
            }

            valueSeries.Add(new TokenDailySeries(values));
        }

        // 3. Aggregates (only days with enough coverage), within the requested range.
        var rows = new List<DailyMetric>();
        void Add(string key, DateOnly day, double value)
        {
            if (day >= rangeStart && day <= yesterday)
            {
                rows.Add(new DailyMetric { Date = day, Key = key, Value = value });
            }
        }

        foreach (var (day, aggregate) in DailySeries.Sum(valueSeries))
        {
            Add(MetricKeys.SolanaValue, day, aggregate.Sum);
        }

        foreach (var (day, aggregate) in DailySeries.Sum(presence.Select(p => p.Series)))
        {
            var present = presence.Where(p => p.Series.Values.ContainsKey(day)).ToList();
            Add(MetricKeys.SolanaTokens, day, aggregate.Count);
            Add(MetricKeys.SolanaRwas, day, present.Select(p => p.RwaId).Distinct(StringComparer.Ordinal).Count());
            Add(MetricKeys.SolanaIssuers, day, present.Select(p => p.IssuerId).OfType<string>().Distinct(StringComparer.Ordinal).Count());
        }

        // Liquidity: daily close of our own snapshots.
        var rangeStartUtc = rangeStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var todayUtc = today.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var liquidityPoints = await db.TokenSnapshots.AsNoTracking()
            .Where(s => s.AtUtc >= rangeStartUtc && s.AtUtc < todayUtc && s.LiquidityUsd != null)
            .Select(s => new { s.TokenId, s.AtUtc, Liquidity = s.LiquidityUsd!.Value })
            .ToListAsync(ct).ConfigureAwait(false);
        var liquiditySeries = liquidityPoints
            .GroupBy(p => p.TokenId)
            .Select(g => new TokenDailySeries(DailySeries.DailyCloses(g.Select(p => (p.AtUtc, p.Liquidity)), today)));
        foreach (var (day, aggregate) in DailySeries.Sum(liquiditySeries))
        {
            Add(MetricKeys.SolanaLiquidity, day, aggregate.Sum);
        }

        // 4. Upsert: replace the rows of the recomputed (day, key) pairs.
        var keys = rows.Select(r => (r.Date, r.Key)).ToHashSet();
        var existing = await db.DailyMetrics.Where(m => m.Date >= rangeStart && m.Date <= yesterday).ToListAsync(ct).ConfigureAwait(false);
        db.DailyMetrics.RemoveRange(existing.Where(m => keys.Contains((m.Date, m.Key))));
        db.DailyMetrics.AddRange(rows);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var publishedDays = rows.Where(r => r.Key == MetricKeys.SolanaValue).Select(r => r.Date).Distinct().Count();
        return new SyncJobResult(rows.Count,
            $"{days} days requested for {charts.Count} coins ({failedCoins.Count} failed); {publishedDays} value days published, others skipped for coverage.");
    }
}
