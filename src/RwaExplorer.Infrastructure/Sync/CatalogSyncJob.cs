using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// "What exists?" — issuers, tokenized RWAs and their Solana tokens (mint, issuer, coin id).
/// Cost: 1 (issuers) + ~5 (markets pages) + 1 per RWA detailed (≈ 1,100 on Pro, 50 on Demo).
/// Only Solana tokens are stored (other chains: backlog B1).
/// </summary>
public sealed class CatalogSyncJob(
    ICoinGeckoClient client,
    AppDbContext db,
    IOptions<SyncOptions> options,
    TimeProvider time,
    ILogger<CatalogSyncJob> logger) : ISyncJob
{
    public const string JobName = "catalog";

    /// <summary>Demo default when <see cref="SyncOptions.CatalogMaxRwas"/> is not set.</summary>
    public const int DemoMaxRwas = 50;

    private const int MaxMarketPages = 20;

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromHours(options.Value.CatalogIntervalHours);

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;

        // 1. Issuers
        var issuers = await db.Issuers.ToDictionaryAsync(i => i.Id, ct).ConfigureAwait(false);
        foreach (var dto in await client.GetRwaIssuersAsync(ct).ConfigureAwait(false))
        {
            UpsertIssuer(issuers, dto.Id, dto.Name, now);
        }

        // 2. Tokenized RWAs, largest first (by aggregated tokenized market cap)
        var markets = new List<RwaMarketDto>();
        for (var page = 1; page <= MaxMarketPages; page++)
        {
            var batch = await client.GetRwaMarketsAsync(page, 250, ct).ConfigureAwait(false);
            markets.AddRange(batch);
            if (batch.Count < 250)
            {
                break;
            }
        }

        var max = options.Value.CatalogMaxRwas ?? (client.Plan == CoinGeckoPlan.Demo ? DemoMaxRwas : int.MaxValue);
        var selected = markets
            .DistinctBy(m => m.Id)
            .OrderByDescending(m => m.TokenizedMarketData?.MarketCap ?? 0)
            .Take(max)
            .ToList();

        // 3. Details → Solana tokens
        var rwas = await db.Rwas.ToDictionaryAsync(r => r.Id, ct).ConfigureAwait(false);
        var tokens = await db.Tokens.Where(t => t.Chain == Chains.Solana)
            .ToDictionaryAsync(t => t.Address, StringComparer.Ordinal, ct).ConfigureAwait(false);

        int failures = 0, solanaRwas = 0, solanaTokens = 0;
        foreach (var market in selected)
        {
            RwaDetailDto? detail;
            try
            {
                detail = await client.GetRwaAsync(market.Id, ct).ConfigureAwait(false);
            }
            catch (CoinGeckoException ex)
            {
                failures++;
                logger.LogWarning("Catalog: RWA {Rwa} skipped: {Error}", market.Id, ex.Message);
                continue;
            }

            var solana = detail?.Tokens?
                .Select(t => (Token: t, Mint: t.Platforms?.GetValueOrDefault(Chains.Solana)?.Trim()))
                .Where(x => !string.IsNullOrEmpty(x.Mint))
                .ToList();
            if (detail is null || solana is null || solana.Count == 0)
            {
                continue;
            }

            if (!rwas.TryGetValue(detail.Id, out var rwa))
            {
                rwa = new Rwa { Id = detail.Id, Name = detail.Name, Symbol = detail.Symbol };
                rwas[detail.Id] = rwa;
                db.Rwas.Add(rwa);
            }

            rwa.Name = detail.Name;
            rwa.Symbol = detail.Symbol;
            rwa.AssetType = detail.AssetType ?? market.AssetType;
            rwa.ImageUrl = market.Image ?? detail.Image?.Small;
            rwa.UpdatedAtUtc = now;
            solanaRwas++;

            foreach (var (dto, mint) in solana)
            {
                var issuerId = dto.IssuerDetails?.Id;
                if (!string.IsNullOrEmpty(issuerId) && !issuers.ContainsKey(issuerId))
                {
                    UpsertIssuer(issuers, issuerId, dto.IssuerDetails?.Name ?? issuerId, now);
                }

                if (!tokens.TryGetValue(mint!, out var token))
                {
                    token = new Token { RwaId = detail.Id, Chain = Chains.Solana, Address = mint!, FirstSeenAtUtc = now };
                    tokens[mint!] = token;
                    db.Tokens.Add(token);
                }

                token.RwaId = detail.Id;
                token.IssuerId = string.IsNullOrEmpty(issuerId) ? null : issuerId;
                token.CoinGeckoCoinId = dto.Id;
                token.Symbol = dto.Symbol;
                token.Name = dto.Name;
                token.LastSeenAtUtc = now;
                solanaTokens++;
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var message = $"{solanaRwas} RWAs with Solana tokens among {selected.Count} checked ({markets.Count} tokenized); {failures} failures.";
        if (selected.Count > 0 && failures > selected.Count / 5)
        {
            // Partial data is kept, but the run is not a success: retried after the failure backoff.
            throw new CoinGeckoException($"Catalog: too many failures. {message}");
        }

        return new SyncJobResult(solanaTokens, message);

        void UpsertIssuer(Dictionary<string, Issuer> known, string id, string name, DateTime at)
        {
            if (!known.TryGetValue(id, out var issuer))
            {
                issuer = new Issuer { Id = id, Name = name };
                known[id] = issuer;
                db.Issuers.Add(issuer);
            }

            issuer.Name = name;
            issuer.UpdatedAtUtc = at;
        }
    }
}
