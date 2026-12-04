using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RwaExplorer.Core.Domain;
using RwaExplorer.Core.Wallet;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Wallet;

/// <summary>RWA exposure of a Solana wallet, computed on request.</summary>
public interface IWalletReader
{
    /// <summary>
    /// Fetches the wallet's balances and matches them against the RWA catalog.
    /// Throws <see cref="ArgumentException"/> for an invalid address, <see cref="PlanRestrictedException"/> when the
    /// configured CoinGecko plan has no wallet endpoint, and <see cref="CoinGeckoException"/> for other API errors.
    /// </summary>
    Task<WalletExposure> GetExposureAsync(string address, CancellationToken ct = default);
}

/// <summary>
/// Wallet balances (CoinGecko, all pages up to <see cref="MaxPages"/>) joined with the latest snapshot of the held
/// Solana RWA tokens. Privacy: wallet data is never written to the database and never logged; the result only lives
/// in the memory cache for <see cref="CacheDuration"/>, so reloading a page does not cost API calls.
/// </summary>
public sealed class WalletReader : IWalletReader
{
    /// <summary>Upper bound on API calls for one wallet (5 × 100 balances).</summary>
    public const int MaxPages = 5;

    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private const string CacheKeyPrefix = "wallet-exposure:";

    private readonly ICoinGeckoClient _client;
    private readonly AppDbContext _db;
    private readonly IMemoryCache _cache;

    public WalletReader(ICoinGeckoClient client, AppDbContext db, IMemoryCache cache)
    {
        _client = client;
        _db = db;
        _cache = cache;
    }

    public async Task<WalletExposure> GetExposureAsync(string address, CancellationToken ct = default)
    {
        string? normalized = SolanaAddress.Normalize(address);
        if (normalized == null)
        {
            // The value itself is not echoed: it may be a wallet address with a typo.
            throw new ArgumentException("Not a valid Solana address.", nameof(address));
        }

        string key = CacheKeyPrefix + normalized;
        WalletExposure? cached;
        if (_cache.TryGetValue(key, out cached) && cached != null)
        {
            return cached;
        }

        (List<WalletHolding> holdings, bool truncated) = await FetchHoldingsAsync(normalized, ct).ConfigureAwait(false);
        List<WalletRwaToken> tokens = await LoadRwaTokensAsync(holdings.Select(h => h.Mint).ToList(), ct).ConfigureAwait(false);
        WalletExposure exposure = WalletExposureService.Compute(holdings, tokens) with { BalancesTruncated = truncated };

        var options = new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = CacheDuration,
            Size = 1,
        };
        _cache.Set(key, exposure, options);
        return exposure;
    }

    /// <summary>
    /// Every Solana balance of the wallet, one per mint. Pages are read until one is shorter than the page size,
    /// brings no new mint (an API that ignores the page parameter), or <see cref="MaxPages"/> is reached.
    /// </summary>
    private async Task<(List<WalletHolding> Holdings, bool Truncated)> FetchHoldingsAsync(string address, CancellationToken ct)
    {
        var holdings = new List<WalletHolding>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int page = 1; page <= MaxPages; page++)
        {
            WalletBalancesDto? dto = await _client.GetSolanaWalletBalancesAsync(address, page, ct).ConfigureAwait(false);
            if (dto == null || dto.Balances == null || dto.Balances.Count == 0)
            {
                return (holdings, false);
            }

            int added = 0;
            foreach (WalletBalanceDto balance in dto.Balances)
            {
                if (string.IsNullOrWhiteSpace(balance.Address))
                {
                    continue;
                }

                if (balance.Network != null && !string.Equals(balance.Network, Chains.Solana, StringComparison.Ordinal))
                {
                    continue;
                }

                if (seen.Add(balance.Address))
                {
                    holdings.Add(new WalletHolding(
                        balance.Address, balance.Balance, balance.PriceUsd, balance.ValueUsd, balance.Symbol, balance.Name));
                    added++;
                }
            }

            if (dto.Balances.Count < CoinGeckoClient.WalletBalancesPerPage || added == 0)
            {
                return (holdings, false);
            }
        }

        return (holdings, true);
    }

    /// <summary>The Solana RWA tokens among <paramref name="mints"/>, with their latest snapshot when they have one.</summary>
    private async Task<List<WalletRwaToken>> LoadRwaTokensAsync(List<string> mints, CancellationToken ct)
    {
        if (mints.Count == 0)
        {
            return new List<WalletRwaToken>();
        }

        // Anonymous projections: "var" is required.
        var tokens = await _db.Tokens.AsNoTracking()
            .Where(t => t.Chain == Chains.Solana && mints.Contains(t.Address))
            .Select(t => new
            {
                t.Id,
                t.Address,
                t.Symbol,
                t.Name,
                t.RwaId,
                RwaName = t.Rwa!.Name,
                RwaSymbol = t.Rwa.Symbol,
                t.Rwa.AssetType,
                t.IssuerId,
                IssuerName = t.Issuer!.Name,
            })
            .ToListAsync(ct).ConfigureAwait(false);

        if (tokens.Count == 0)
        {
            return new List<WalletRwaToken>();
        }

        List<int> tokenIds = tokens.Select(t => t.Id).ToList();
        var snapshots = await _db.TokenSnapshots.AsNoTracking()
            .Where(s => tokenIds.Contains(s.TokenId)
                && s.AtUtc == _db.TokenSnapshots.Where(x => x.TokenId == s.TokenId).Max(x => x.AtUtc))
            .Select(s => new { s.TokenId, s.ReferencePriceUsd, s.LiquidityUsd, s.LiquidityClass })
            .ToListAsync(ct).ConfigureAwait(false);

        var result = new List<WalletRwaToken>();
        foreach (var token in tokens)
        {
            var snapshot = snapshots.FirstOrDefault(s => s.TokenId == token.Id);
            double? price = null;
            double? liquidity = null;
            LiquidityClass liquidityClass = LiquidityClass.NoData;
            if (snapshot != null)
            {
                price = snapshot.ReferencePriceUsd;
                liquidity = snapshot.LiquidityUsd;
                liquidityClass = snapshot.LiquidityClass;
            }

            result.Add(new WalletRwaToken(
                token.Id, token.Address, token.Symbol, token.Name, token.RwaId, token.RwaName, token.RwaSymbol,
                token.AssetType, token.IssuerId, token.IssuerName, price, liquidity, liquidityClass));
        }

        return result;
    }
}
