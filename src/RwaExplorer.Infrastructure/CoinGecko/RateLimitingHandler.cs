using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace RwaExplorer.Infrastructure.CoinGecko;

/// <summary>
/// Process-wide CoinGecko throttle (singleton). The per-minute limit is per API key and shared
/// with any other project using the same key, so the app stays below it on its own side.
/// </summary>
public sealed class CoinGeckoRateLimiter : IDisposable
{
    private readonly SlidingWindowRateLimiter _limiter;

    public CoinGeckoRateLimiter(IOptions<CoinGeckoOptions> options)
    {
        _limiter = new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions
        {
            PermitLimit = options.Value.EffectiveRequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            QueueLimit = 10_000,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        });
    }

    public ValueTask<RateLimitLease> AcquireAsync(CancellationToken cancellationToken)
    {
        return _limiter.AcquireAsync(1, cancellationToken);
    }

    public void Dispose()
    {
        _limiter.Dispose();
    }
}

/// <summary>Counts real HTTP calls sent to CoinGecko (each retry attempt counts), for the sync journal.</summary>
public sealed class CoinGeckoCallCounter
{
    private long _total;

    public long Total
    {
        get { return Interlocked.Read(ref _total); }
    }

    public void Increment()
    {
        Interlocked.Increment(ref _total);
    }
}

/// <summary>
/// Applies <see cref="CoinGeckoRateLimiter"/> to every request and counts it. Registered inside the resilience
/// handler, so each retry attempt is throttled too. Handler instances are recycled by
/// IHttpClientFactory; the limiter itself is a singleton, so the budget survives recycling.
/// </summary>
public sealed class RateLimitingHandler : DelegatingHandler
{
    private readonly CoinGeckoRateLimiter _limiter;
    private readonly CoinGeckoCallCounter _counter;

    public RateLimitingHandler(CoinGeckoRateLimiter limiter, CoinGeckoCallCounter counter)
    {
        _limiter = limiter;
        _counter = counter;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using RateLimitLease lease = await _limiter.AcquireAsync(cancellationToken).ConfigureAwait(false);
        if (!lease.IsAcquired)
        {
            throw new CoinGeckoException("Client-side CoinGecko rate limit queue is full.");
        }

        _counter.Increment();
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
