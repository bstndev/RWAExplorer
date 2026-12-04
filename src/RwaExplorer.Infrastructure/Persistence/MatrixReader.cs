using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>Reads the RWA × issuer matrix of Solana tokens from the database. Never calls the API.</summary>
public sealed class MatrixReader
{
    private readonly AppDbContext _db;

    public MatrixReader(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>The latest snapshot of every Solana token that has one, with its token, RWA and issuer.</summary>
    public async Task<IReadOnlyList<TokenStateRow>> LatestRowsAsync(CancellationToken ct = default)
    {
        return await TokenStateQuery.ReadAsync(_db, null, null, ct).ConfigureAwait(false);
    }

    /// <summary>The matrix of the latest market state, filtered.</summary>
    public async Task<RwaIssuerMatrix> BuildAsync(MatrixFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        IReadOnlyList<TokenStateRow> rows = await LatestRowsAsync(ct).ConfigureAwait(false);
        return MatrixBuilder.Build(rows, filter);
    }
}
