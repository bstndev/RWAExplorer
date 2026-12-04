using Microsoft.EntityFrameworkCore;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Infrastructure.Persistence;

/// <summary>
/// One snapshot per Solana token, joined with its token, RWA and issuer. Shared by the readers of the matrix
/// and of the market state. Never calls the API.
/// </summary>
internal static class TokenStateQuery
{
    /// <summary>
    /// For each Solana token, its latest snapshot at or before <paramref name="atUtc"/> (the latest of all when null).
    /// When <paramref name="notBeforeUtc"/> is given, a token whose snapshot is older than it is left out.
    /// Rows are sorted by token id.
    /// </summary>
    public static async Task<List<TokenStateRow>> ReadAsync(
        AppDbContext db, DateTime? atUtc, DateTime? notBeforeUtc, CancellationToken ct)
    {
        IQueryable<TokenSnapshot> snapshots = db.TokenSnapshots.AsNoTracking()
            .Where(s => s.Token!.Chain == Chains.Solana);

        if (atUtc == null)
        {
            snapshots = snapshots.Where(s =>
                s.AtUtc == db.TokenSnapshots.Where(x => x.TokenId == s.TokenId).Max(x => x.AtUtc));
        }
        else
        {
            DateTime at = atUtc.Value;
            snapshots = snapshots.Where(s =>
                s.AtUtc == db.TokenSnapshots.Where(x => x.TokenId == s.TokenId && x.AtUtc <= at).Max(x => x.AtUtc));
        }

        if (notBeforeUtc != null)
        {
            DateTime from = notBeforeUtc.Value;
            snapshots = snapshots.Where(s => s.AtUtc >= from);
        }

        // Anonymous projection: "var" is required.
        var rows = await snapshots
            .Select(s => new
            {
                s.TokenId,
                s.Token!.Address,
                s.Token.Symbol,
                s.Token.Name,
                s.Token.RwaId,
                RwaName = s.Token.Rwa!.Name,
                RwaSymbol = s.Token.Rwa.Symbol,
                s.Token.Rwa.AssetType,
                s.Token.IssuerId,
                IssuerName = s.Token.Issuer!.Name,
                s.Token.FirstSeenAtUtc,
                s.AtUtc,
                s.ReferencePriceUsd,
                s.OnchainPriceUsd,
                s.SolanaValueUsd,
                s.ValueStatus,
                s.LiquidityUsd,
                s.LiquidityClass,
                s.Volume24hUsd,
                s.PriceChange24hPct,
                s.PriceAnomaly,
            })
            .ToListAsync(ct).ConfigureAwait(false);

        return rows
            .Select(r => new TokenStateRow
            {
                TokenId = r.TokenId,
                Mint = r.Address,
                Symbol = r.Symbol,
                Name = r.Name,
                RwaId = r.RwaId,
                RwaName = r.RwaName,
                RwaSymbol = r.RwaSymbol,
                AssetType = r.AssetType,
                IssuerId = r.IssuerId,
                IssuerName = r.IssuerName,
                FirstSeenAtUtc = AsUtc(r.FirstSeenAtUtc),
                SnapshotAtUtc = AsUtc(r.AtUtc),
                ReferencePriceUsd = r.ReferencePriceUsd,
                OnchainPriceUsd = r.OnchainPriceUsd,
                SolanaValueUsd = r.SolanaValueUsd,
                ValueStatus = r.ValueStatus,
                LiquidityUsd = r.LiquidityUsd,
                LiquidityClass = r.LiquidityClass,
                Volume24hUsd = r.Volume24hUsd,
                PriceChange24hPct = r.PriceChange24hPct,
                PriceAnomaly = r.PriceAnomaly,
            })
            .OrderBy(r => r.TokenId)
            .ToList();
    }

    /// <summary>SQLite does not keep DateTime.Kind: every stored time is UTC.</summary>
    private static DateTime AsUtc(DateTime value)
    {
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
