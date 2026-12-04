using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Infrastructure.Pools;

/// <summary>Why <see cref="TokenPoolsResult.Pools"/> holds what it holds.</summary>
public enum TokenPoolsStatus
{
    /// <summary>Pools fetched (possibly none: the token has no DEX pool).</summary>
    Ok = 0,
    /// <summary>No CoinGecko API key configured: the API was not called.</summary>
    NotConfigured = 1,
    /// <summary>The call failed or timed out and no earlier result was available.</summary>
    Unavailable = 2,
}

/// <summary>One DEX pool of a token on Solana, as listed by the onchain (GeckoTerminal) endpoint.</summary>
public sealed record TokenPool(
    string? Address,
    string? Name,
    double? PriceUsd,
    double? ReserveUsd,
    double? Volume24hUsd,
    DateTime? CreatedAtUtc);

/// <param name="Pools">Largest reserve first.</param>
/// <param name="FetchedAtUtc">When the pools were fetched; null when they could not be.</param>
/// <param name="IsFallback">True when the live call failed and an earlier result is shown instead.</param>
public sealed record TokenPoolsResult(
    TokenPoolsStatus Status,
    IReadOnlyList<TokenPool> Pools,
    DateTime? FetchedAtUtc,
    bool IsFallback);

/// <summary>
/// Live DEX pools of a Solana token (<c>/onchain/networks/solana/tokens/{mint}/pools</c>), for the token page.
/// A result is cached in memory for <see cref="FreshFor"/>, so reloading the page costs no call. When a call fails,
/// the last good result (kept for <see cref="KeepLastGoodFor"/>) is shown, flagged as a fallback; without one, the
/// page shows "n/a". The page never waits more than <see cref="Timeout"/> for the API.
/// </summary>
public sealed class TokenPoolsReader
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan KeepLastGoodFor = TimeSpan.FromHours(6);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    private const string FreshKeyPrefix = "token-pools:fresh:";
    private const string LastGoodKeyPrefix = "token-pools:last-good:";

    private readonly ICoinGeckoClient _client;
    private readonly IMemoryCache _cache;
    private readonly IOptions<CoinGeckoOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<TokenPoolsReader> _logger;

    public TokenPoolsReader(
        ICoinGeckoClient client,
        IMemoryCache cache,
        IOptions<CoinGeckoOptions> options,
        TimeProvider time,
        ILogger<TokenPoolsReader> logger)
    {
        _client = client;
        _cache = cache;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public async Task<TokenPoolsResult> GetAsync(string mint, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mint);

        TokenPoolsResult? fresh;
        if (_cache.TryGetValue(FreshKeyPrefix + mint, out fresh) && fresh != null)
        {
            return fresh;
        }

        if (string.IsNullOrWhiteSpace(_options.Value.ApiKey))
        {
            return new TokenPoolsResult(TokenPoolsStatus.NotConfigured, Array.Empty<TokenPool>(), null, false);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            IReadOnlyList<OnchainPoolDto> dtos = await _client.GetSolanaTokenPoolsAsync(mint, timeout.Token).ConfigureAwait(false);
            List<TokenPool> pools = dtos
                .Select(d => new TokenPool(
                    d.Address, d.Name, Usable(d.BaseTokenPriceUsd), Usable(d.ReserveInUsd), Usable(d.VolumeUsd?.H24), d.PoolCreatedAt))
                .OrderBy(p => p.ReserveUsd == null ? 1 : 0)
                .ThenByDescending(p => p.ReserveUsd ?? 0)
                .ToList();

            var result = new TokenPoolsResult(TokenPoolsStatus.Ok, pools, _time.GetUtcNow().UtcDateTime, false);
            Store(FreshKeyPrefix + mint, result, FreshFor);
            Store(LastGoodKeyPrefix + mint, result, KeepLastGoodFor);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Timeout, plan restriction, HTTP or parsing error: the page renders anyway.
            _logger.LogWarning("Pools of a token could not be fetched: {Error}", ex.Message);
            TokenPoolsResult? lastGood;
            if (_cache.TryGetValue(LastGoodKeyPrefix + mint, out lastGood) && lastGood != null)
            {
                return lastGood with { IsFallback = true };
            }

            return new TokenPoolsResult(TokenPoolsStatus.Unavailable, Array.Empty<TokenPool>(), null, false);
        }
    }

    private void Store(string key, TokenPoolsResult result, TimeSpan duration)
    {
        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = duration,
            Size = 1,
        };
        _cache.Set(key, result, options);
    }

    /// <summary>A number from the API is used only when finite and not negative; otherwise it is unknown (null).</summary>
    private static double? Usable(double? value)
    {
        if (value == null || !double.IsFinite(value.Value) || value.Value < 0)
        {
            return null;
        }

        return value.Value;
    }
}
