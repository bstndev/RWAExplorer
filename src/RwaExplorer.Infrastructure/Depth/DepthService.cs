using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Infrastructure.Depth;

/// <summary>Configuration section "Depth".</summary>
public sealed class DepthOptions
{
    public const string SectionName = "Depth";

    /// <summary>Stored depth older than this is refreshed when an RWA or token page asks for it.</summary>
    public int MaxAgeMinutes { get; set; } = 60;

    /// <summary>Ticker pages read per RWA (100 tickers each).</summary>
    public int MaxPages { get; set; } = CoinGeckoClientExtensions.DefaultMaxTickerPages;

    /// <summary>After a failed refresh of an RWA, wait this long before calling the API again for it.</summary>
    public int FailureBackoffMinutes { get; set; } = 15;
}

/// <summary>
/// Market depth (cost to move the price by ±2%) of the Solana tokens of an RWA, read on demand.
/// <para>
/// There is no background job: the RWA and token pages read the stored state with <see cref="GetAsync"/> and ask
/// for <see cref="RefreshIfStaleAsync"/>, which calls <c>/rwas/{id}/tickers</c> only when the stored state is
/// missing or older than <see cref="DepthOptions.MaxAgeMinutes"/>, and only when sync is enabled (the shipped
/// database already holds the last depth, so the app runs without any API key).
/// </para>
/// Singleton: it holds one lock per RWA, so concurrent page views of the same RWA trigger a single fetch.
/// </summary>
public sealed class DepthService : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly IOptions<SyncOptions> _syncOptions;
    private readonly IOptions<DepthOptions> _options;
    private readonly ILogger<DepthService> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastFailures = new ConcurrentDictionary<string, DateTimeOffset>(StringComparer.Ordinal);

    public DepthService(
        IServiceScopeFactory scopes,
        TimeProvider time,
        IOptions<SyncOptions> syncOptions,
        IOptions<DepthOptions> options,
        ILogger<DepthService> logger)
    {
        _scopes = scopes;
        _time = time;
        _syncOptions = syncOptions;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Stored depth of the RWA's Solana tokens, with their pools (largest volume first). A token never fetched has
    /// no row: its depth is unknown.
    /// </summary>
    public async Task<IReadOnlyList<TokenDepth>> GetAsync(string rwaId, CancellationToken ct = default)
    {
        using IServiceScope scope = _scopes.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TokenDepths
            .AsNoTracking()
            .Include(d => d.Token)
            .Include(d => d.Pools.OrderByDescending(p => p.Volume24hUsd))
            .Where(d => d.Token!.RwaId == rwaId && d.Token.Chain == Chains.Solana)
            .OrderBy(d => d.TokenId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>Stored depth of one token with its pools (largest volume first); null when never fetched.</summary>
    public async Task<TokenDepth?> GetForTokenAsync(int tokenId, CancellationToken ct = default)
    {
        using IServiceScope scope = _scopes.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.TokenDepths
            .AsNoTracking()
            .Include(d => d.Pools.OrderByDescending(p => p.Volume24hUsd))
            .SingleOrDefaultAsync(d => d.TokenId == tokenId, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Refreshes the depth of the RWA's Solana tokens when sync is enabled and the stored state is missing or too
    /// old. On failure the previous state is kept and the RWA is not retried before the backoff.
    /// </summary>
    /// <returns>True when new depth was stored.</returns>
    public async Task<bool> RefreshIfStaleAsync(string rwaId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rwaId);
        if (!_syncOptions.Value.Enabled || InFailureBackoff(rwaId))
        {
            return false;
        }

        SemaphoreSlim gate = _locks.GetOrAdd(rwaId, id => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // A concurrent caller may have refreshed (or failed) while this one was waiting: everything is re-read.
            if (InFailureBackoff(rwaId))
            {
                return false;
            }

            return await RefreshLockedAsync(rwaId, ct).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        foreach (SemaphoreSlim gate in _locks.Values)
        {
            gate.Dispose();
        }
    }

    private async Task<bool> RefreshLockedAsync(string rwaId, CancellationToken ct)
    {
        using IServiceScope scope = _scopes.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        List<Token> tokens = await db.Tokens
            .AsNoTracking()
            .Where(t => t.RwaId == rwaId && t.Chain == Chains.Solana)
            .OrderBy(t => t.Id)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (tokens.Count == 0)
        {
            return false;
        }

        List<int> tokenIds = tokens.Select(t => t.Id).ToList();
        List<DateTime> fetchedAt = await db.TokenDepths
            .Where(d => tokenIds.Contains(d.TokenId))
            .Select(d => d.FetchedAtUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        DateTime now = _time.GetUtcNow().UtcDateTime;
        if (!IsStale(fetchedAt, tokens.Count, now))
        {
            return false;
        }

        ICoinGeckoClient client = scope.ServiceProvider.GetRequiredService<ICoinGeckoClient>();
        if (client.Plan != CoinGeckoPlan.Pro)
        {
            // Tickers with depth need a paid plan: keep whatever the database holds.
            return false;
        }

        try
        {
            IReadOnlyList<TickerDto>? tickers = await client.GetAllRwaTickersAsync(rwaId, _options.Value.MaxPages, ct).ConfigureAwait(false);
            if (tickers == null)
            {
                RecordFailure(rwaId, "RWA unknown to CoinGecko");
                return false;
            }

            List<DepthTokenInput> inputs = tokens.Select(t => new DepthTokenInput(t.Id, t.Address)).ToList();
            IReadOnlyList<TokenDepthResult> results = DepthAggregator.Aggregate(tickers.Select(DepthTickerMapping.ToDepthTicker), inputs);
            await ReplaceAsync(db, tokenIds, results, now, ct).ConfigureAwait(false);

            _lastFailures.TryRemove(rwaId, out DateTimeOffset _);
            _logger.LogInformation(
                "Depth: {Rwa} refreshed from {Tickers} tickers, {Pools} Solana pools for {Tokens} tokens.",
                rwaId, tickers.Count, results.Sum(r => r.PoolCount), results.Count);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Plan restriction, HTTP or database error: the page keeps showing the previous depth.
            RecordFailure(rwaId, ex.Message);
            return false;
        }
    }

    /// <summary>Replaces the depth rows of these tokens (and their pools) in one transaction.</summary>
    private static async Task ReplaceAsync(
        AppDbContext db, List<int> tokenIds, IReadOnlyList<TokenDepthResult> results, DateTime now, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await db.TokenDepthPools.Where(p => tokenIds.Contains(p.TokenId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.TokenDepths.Where(d => tokenIds.Contains(d.TokenId)).ExecuteDeleteAsync(ct).ConfigureAwait(false);

        foreach (TokenDepthResult result in results)
        {
            var depth = new TokenDepth
            {
                TokenId = result.TokenId,
                FetchedAtUtc = now,
                CostToMoveUp2PctUsd = result.CostToMoveUp2PctUsd,
                CostToMoveDown2PctUsd = result.CostToMoveDown2PctUsd,
                PoolCount = result.PoolCount,
                CountedPoolCount = result.CountedPoolCount,
            };
            foreach (PoolDepth pool in result.Pools)
            {
                depth.Pools.Add(new TokenDepthPool
                {
                    MarketName = pool.MarketName,
                    MarketId = pool.MarketId,
                    QuoteAddress = pool.QuoteAddress,
                    CostToMoveUp2PctUsd = pool.CostToMoveUp2PctUsd,
                    CostToMoveDown2PctUsd = pool.CostToMoveDown2PctUsd,
                    Volume24hUsd = pool.VolumeUsd,
                    IsStale = pool.IsStale,
                    IsAnomaly = pool.IsAnomaly,
                });
            }

            db.TokenDepths.Add(depth);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Stale when a token has never been fetched or the oldest fetch is older than the maximum age.</summary>
    private bool IsStale(List<DateTime> fetchedAt, int tokenCount, DateTime now)
    {
        if (fetchedAt.Count < tokenCount)
        {
            return true;
        }

        DateTime oldest = fetchedAt.Min();
        return now - oldest > TimeSpan.FromMinutes(_options.Value.MaxAgeMinutes);
    }

    private bool InFailureBackoff(string rwaId)
    {
        if (!_lastFailures.TryGetValue(rwaId, out DateTimeOffset failedAt))
        {
            return false;
        }

        return _time.GetUtcNow() - failedAt < TimeSpan.FromMinutes(_options.Value.FailureBackoffMinutes);
    }

    private void RecordFailure(string rwaId, string reason)
    {
        _lastFailures[rwaId] = _time.GetUtcNow();
        _logger.LogWarning("Depth: refresh of {Rwa} failed, previous depth kept: {Error}", rwaId, reason);
    }
}
