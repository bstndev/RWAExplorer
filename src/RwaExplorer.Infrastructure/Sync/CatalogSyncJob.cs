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
/// Only Solana tokens are stored for now.
/// </summary>
public sealed class CatalogSyncJob : ISyncJob
{
    public const string JobName = "catalog";

    /// <summary>Demo default when <see cref="SyncOptions.CatalogMaxRwas"/> is not set.</summary>
    public const int DemoMaxRwas = 50;

    private const int MaxMarketPages = 20;

    private readonly ICoinGeckoClient _client;
    private readonly AppDbContext _db;
    private readonly IOptions<SyncOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<CatalogSyncJob> _logger;

    public CatalogSyncJob(
        ICoinGeckoClient client,
        AppDbContext db,
        IOptions<SyncOptions> options,
        TimeProvider time,
        ILogger<CatalogSyncJob> logger)
    {
        _client = client;
        _db = db;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public string Name
    {
        get { return JobName; }
    }

    public TimeSpan Interval
    {
        get { return TimeSpan.FromHours(_options.Value.CatalogIntervalHours); }
    }

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;

        // 1. Issuers
        Dictionary<string, Issuer> issuers = await _db.Issuers.ToDictionaryAsync(i => i.Id, ct).ConfigureAwait(false);
        IReadOnlyList<RwaIssuerDto> issuerDtos = await _client.GetRwaIssuersAsync(ct).ConfigureAwait(false);
        foreach (RwaIssuerDto dto in issuerDtos)
        {
            UpsertIssuer(issuers, dto.Id, dto.Name, now);
        }

        // 2. Tokenized RWAs, largest first (by aggregated tokenized market cap)
        var markets = new List<RwaMarketDto>();
        for (int page = 1; page <= MaxMarketPages; page++)
        {
            IReadOnlyList<RwaMarketDto> batch = await _client.GetRwaMarketsAsync(page, 250, ct).ConfigureAwait(false);
            markets.AddRange(batch);
            if (batch.Count < 250)
            {
                break;
            }
        }

        int max = MaxRwas();
        List<RwaMarketDto> selected = markets
            .DistinctBy(m => m.Id)
            .OrderByDescending(m => m.TokenizedMarketData?.MarketCap ?? 0)
            .Take(max)
            .ToList();

        // 3. Details → Solana tokens
        Dictionary<string, Rwa> rwas = await _db.Rwas.ToDictionaryAsync(r => r.Id, ct).ConfigureAwait(false);
        Dictionary<string, Token> tokens = await _db.Tokens.Where(t => t.Chain == Chains.Solana)
            .ToDictionaryAsync(t => t.Address, StringComparer.Ordinal, ct).ConfigureAwait(false);

        int failures = 0;
        int solanaRwas = 0;
        int solanaTokens = 0;
        foreach (RwaMarketDto market in selected)
        {
            RwaDetailDto? detail;
            try
            {
                detail = await _client.GetRwaAsync(market.Id, ct).ConfigureAwait(false);
            }
            catch (CoinGeckoException ex)
            {
                failures++;
                _logger.LogWarning("Catalog: RWA {Rwa} skipped: {Error}", market.Id, ex.Message);
                continue;
            }

            if (detail == null)
            {
                continue;
            }

            List<(RwaTokenDto Token, string Mint)> solana = SolanaTokens(detail);
            if (solana.Count == 0)
            {
                continue;
            }

            if (!rwas.TryGetValue(detail.Id, out Rwa? rwa))
            {
                rwa = new Rwa { Id = detail.Id, Name = detail.Name, Symbol = detail.Symbol };
                rwas[detail.Id] = rwa;
                _db.Rwas.Add(rwa);
            }

            rwa.Name = detail.Name;
            rwa.Symbol = detail.Symbol;
            rwa.AssetType = detail.AssetType ?? market.AssetType;
            rwa.ImageUrl = market.Image ?? detail.Image?.Small;
            rwa.UpdatedAtUtc = now;
            solanaRwas++;

            foreach ((RwaTokenDto dto, string mint) in solana)
            {
                string? issuerId = dto.IssuerDetails?.Id;
                if (!string.IsNullOrEmpty(issuerId) && !issuers.ContainsKey(issuerId))
                {
                    UpsertIssuer(issuers, issuerId, dto.IssuerDetails?.Name ?? issuerId, now);
                }

                if (!tokens.TryGetValue(mint, out Token? token))
                {
                    token = new Token { RwaId = detail.Id, Chain = Chains.Solana, Address = mint, FirstSeenAtUtc = now };
                    tokens[mint] = token;
                    _db.Tokens.Add(token);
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

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        string message = $"{solanaRwas} RWAs with Solana tokens among {selected.Count} checked ({markets.Count} tokenized); {failures} failures.";
        if (selected.Count > 0 && failures > selected.Count / 5)
        {
            // Partial data is kept, but the run is not a success: retried after the failure backoff.
            throw new CoinGeckoException($"Catalog: too many failures. {message}");
        }

        return new SyncJobResult(solanaTokens, message);
    }

    /// <summary>Max RWAs to detail: the configured value, else 50 on Demo and all on Pro.</summary>
    private int MaxRwas()
    {
        if (_options.Value.CatalogMaxRwas != null)
        {
            return _options.Value.CatalogMaxRwas.Value;
        }

        if (_client.Plan == CoinGeckoPlan.Demo)
        {
            return DemoMaxRwas;
        }

        return int.MaxValue;
    }

    /// <summary>Tokens of the RWA that have a Solana mint, with the mint trimmed.</summary>
    private static List<(RwaTokenDto Token, string Mint)> SolanaTokens(RwaDetailDto detail)
    {
        var result = new List<(RwaTokenDto Token, string Mint)>();
        if (detail.Tokens == null)
        {
            return result;
        }

        foreach (RwaTokenDto token in detail.Tokens)
        {
            string? mint = token.Platforms?.GetValueOrDefault(Chains.Solana)?.Trim();
            if (!string.IsNullOrEmpty(mint))
            {
                result.Add((token, mint));
            }
        }

        return result;
    }

    private void UpsertIssuer(Dictionary<string, Issuer> known, string id, string name, DateTime at)
    {
        if (!known.TryGetValue(id, out Issuer? issuer))
        {
            issuer = new Issuer { Id = id, Name = name };
            known[id] = issuer;
            _db.Issuers.Add(issuer);
        }

        issuer.Name = name;
        issuer.UpdatedAtUtc = at;
    }
}
