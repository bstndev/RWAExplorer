using Microsoft.Extensions.Caching.Memory;
using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>Reads the RWA × issuer matrix of Solana tokens from the database. Never calls the API.</summary>
public sealed class MatrixReader
{
    private const string RowsCacheKey = "token-state-rows";
    private static readonly TimeSpan RowsCacheDuration = TimeSpan.FromSeconds(60);

    private readonly AppDbContext _db;
    private readonly IMemoryCache? _cache;

    /// <param name="cache">Optional. When given, the latest rows are kept for 60 s (data only changes at each sync).</param>
    public MatrixReader(AppDbContext db, IMemoryCache? cache = null)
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

    /// <summary>The matrix of the latest market state, filtered.</summary>
    public async Task<RwaIssuerMatrix> BuildAsync(MatrixFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        IReadOnlyList<TokenStateRow> rows = await LatestRowsAsync(ct).ConfigureAwait(false);
        return MatrixBuilder.Build(rows, filter);
    }
}
