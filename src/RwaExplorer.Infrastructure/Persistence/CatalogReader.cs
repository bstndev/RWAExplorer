using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>Reads what the list and detail pages (tokens, RWAs, issuers) show. Database only, never the API.</summary>
public sealed class CatalogReader
{
    private const string RowsCacheKey = "token-state-rows";
    private static readonly TimeSpan RowsCacheDuration = TimeSpan.FromSeconds(60);

    private readonly AppDbContext _db;
    private readonly IMemoryCache? _cache;

    /// <param name="cache">Optional. When given, the latest rows are kept for 60 s (data only changes at each sync).</param>
    public CatalogReader(AppDbContext db, IMemoryCache? cache = null)
    {
        _db = db;
        _cache = cache;
    }

    /// <summary>The latest snapshot of every Solana token that has one, with its token, RWA and issuer.</summary>
    public async Task<IReadOnlyList<TokenStateRow>> LatestRowsAsync(CancellationToken ct = default)
    {
        if (_cache == null)
        {
            return await TokenStateQuery.ReadAsync(_db, null, null, ct).ConfigureAwait(false);
        }

        IReadOnlyList<TokenStateRow>? rows;
        if (_cache.TryGetValue(RowsCacheKey, out rows) && rows != null)
        {
            return rows;
        }

        rows = await TokenStateQuery.ReadAsync(_db, null, null, ct).ConfigureAwait(false);
        _cache.Set(RowsCacheKey, rows, RowsCacheDuration);
        return rows;
    }

    /// <summary>The Solana token with this mint (exact, case-sensitive: base58), with its RWA and issuer; null when unknown.</summary>
    public async Task<Token?> FindTokenAsync(string mint, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(mint))
        {
            return null;
        }

        string address = mint.Trim();
        return await _db.Tokens.AsNoTracking()
            .Include(t => t.Rwa)
            .Include(t => t.Issuer)
            .Where(t => t.Chain == Chains.Solana && t.Address == address)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>The RWA with this CoinGecko id; null when unknown.</summary>
    public async Task<Rwa?> FindRwaAsync(string rwaId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rwaId))
        {
            return null;
        }

        string id = rwaId.Trim();
        return await _db.Rwas.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct).ConfigureAwait(false);
    }

    /// <summary>The issuer with this id; null when unknown.</summary>
    public async Task<Issuer?> FindIssuerAsync(string issuerId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(issuerId))
        {
            return null;
        }

        string id = issuerId.Trim();
        return await _db.Issuers.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// History of these tokens since <paramref name="fromUtc"/>: one point per stored snapshot, oldest first.
    /// Every requested token has an entry, empty when it has no snapshot in the period.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, IReadOnlyList<TokenHistoryPoint>>> HistoryAsync(
        IReadOnlyCollection<int> tokenIds, DateTime fromUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tokenIds);
        var result = new Dictionary<int, IReadOnlyList<TokenHistoryPoint>>();
        if (tokenIds.Count == 0)
        {
            return result;
        }

        List<int> ids = tokenIds.Distinct().ToList();
        // Anonymous projection: "var" is required.
        var snapshots = await _db.TokenSnapshots.AsNoTracking()
            .Where(s => ids.Contains(s.TokenId) && s.AtUtc >= fromUtc)
            .OrderBy(s => s.AtUtc)
            .Select(s => new { s.TokenId, s.AtUtc, s.ReferencePriceUsd, s.OnchainPriceUsd, s.SolanaValueUsd, s.ValueStatus })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (int id in ids)
        {
            result[id] = snapshots
                .Where(s => s.TokenId == id)
                .Select(s => TokenHistoryPoint.From(
                    DateTime.SpecifyKind(s.AtUtc, DateTimeKind.Utc), s.ReferencePriceUsd, s.OnchainPriceUsd, s.SolanaValueUsd, s.ValueStatus))
                .ToList();
        }

        return result;
    }

    /// <summary>Last runs of the sync jobs (methodology page: data freshness).</summary>
    public async Task<IReadOnlyList<SyncState>> SyncStatesAsync(CancellationToken ct = default)
    {
        return await _db.SyncStates.AsNoTracking().OrderBy(s => s.JobName).ToListAsync(ct).ConfigureAwait(false);
    }
}
