using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>Reads the market state shown by the pages from the database. Never calls the API.</summary>
public sealed class MarketReader
{
    private readonly AppDbContext _db;

    public MarketReader(AppDbContext db)
    {
        _db = db;
    }

    /// <summary>The most recent snapshot of every Solana token that has one.</summary>
    public async Task<IReadOnlyList<TokenMarketRow>> LatestRowsAsync(CancellationToken ct = default)
    {
        // Anonymous projection: "var" is required.
        var rows = await _db.TokenSnapshots.AsNoTracking()
            .Where(s => s.Token!.Chain == Chains.Solana
                && s.AtUtc == _db.TokenSnapshots.Where(x => x.TokenId == s.TokenId).Max(x => x.AtUtc))
            .Select(s => new
            {
                s.TokenId,
                s.Token!.RwaId,
                s.Token.Rwa!.AssetType,
                s.Token.IssuerId,
                s.SolanaValueUsd,
                s.ValueStatus,
                s.LiquidityUsd,
                s.LiquidityClass,
                s.Volume24hUsd,
            })
            .ToListAsync(ct).ConfigureAwait(false);

        return rows
            .Select(r => new TokenMarketRow(
                r.TokenId, r.RwaId, r.AssetType, r.IssuerId, r.SolanaValueUsd, r.ValueStatus, r.LiquidityUsd, r.LiquidityClass, r.Volume24hUsd))
            .ToList();
    }

    /// <summary>Aggregates of the latest market state, by asset type, issuer and RWA.</summary>
    public async Task<MarketSummary> SummaryAsync(CancellationToken ct = default)
    {
        IReadOnlyList<TokenMarketRow> rows = await LatestRowsAsync(ct).ConfigureAwait(false);
        return MarketAggregator.Summarize(rows);
    }

    /// <summary>Time of the latest snapshot ("Data as of …"), or null when there is none.</summary>
    public async Task<DateTime?> DataAsOfAsync(CancellationToken ct = default)
    {
        return await _db.TokenSnapshots.AsNoTracking().MaxAsync(s => (DateTime?)s.AtUtc, ct).ConfigureAwait(false);
    }
}
