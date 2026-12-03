using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// "What exists?" — issuers, tokenized RWAs and their Solana tokens (mint, issuer, coin id).
/// <list type="number">
/// <item>Every Solana token comes from <c>/rwas/issuers/{id}</c> (1 call per issuer, ≈ 34).</item>
/// <item>RWA names, types and images come from <c>/rwas/markets</c> (≈ 5 pages).</item>
/// <item>A token's RWA is only given by <c>/rwas/{id}</c>, so only <b>new</b> mints cost more. Candidate RWAs come from
/// <c>/rwas/markets</c> and <c>/rwas/list</c> (RWAs without market data are only in the list).
/// First run (no Solana token yet): every candidate is detailed once, largest first (≈ 1,900 calls).
/// Later runs: only the RWAs whose name shares a word with the new mint's name ("Airbnb xStock" → Airbnb),
/// at most <see cref="MaxCandidatesPerMint"/> per mint.</item>
/// </list>
/// Steady state ≈ 40 calls per run. A mint whose RWA is not found is not stored and is retried on the next run.
/// </summary>
public sealed class CatalogSyncJob : ISyncJob
{
    public const string JobName = "catalog";

    /// <summary>Demo default when <see cref="SyncOptions.CatalogMaxRwas"/> is not set.</summary>
    public const int DemoMaxRwas = 50;

    /// <summary>After the first run, RWAs detailed at most to find the RWA of one new mint.</summary>
    public const int MaxCandidatesPerMint = 5;

    private const int MaxMarketPages = 20;

    /// <summary>Words that say nothing about the underlying asset (issuer brands, legal forms, wrappers).</summary>
    private static readonly HashSet<string> NoiseWords = new HashSet<string>(StringComparer.Ordinal)
    {
        "xstock", "xstocks", "ondo", "backpack", "securities", "securitize", "prestocks", "tokenized", "token", "tokens",
        "stock", "stocks", "the", "and", "inc", "corp", "corporation", "company", "ltd", "plc", "class", "shares",
    };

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
        var run = new CatalogRun(_time.GetUtcNow().UtcDateTime);
        run.Issuers = await _db.Issuers.ToDictionaryAsync(i => i.Id, ct).ConfigureAwait(false);
        run.Rwas = await _db.Rwas.ToDictionaryAsync(r => r.Id, ct).ConfigureAwait(false);
        run.Tokens = await _db.Tokens.Where(t => t.Chain == Chains.Solana)
            .ToDictionaryAsync(t => t.Address, StringComparer.Ordinal, ct).ConfigureAwait(false);
        bool firstRun = run.Tokens.Count == 0;

        // 1. Issuers
        IReadOnlyList<RwaIssuerDto> issuerDtos = await _client.GetRwaIssuersAsync(ct).ConfigureAwait(false);
        foreach (RwaIssuerDto dto in issuerDtos)
        {
            UpsertIssuer(run, dto.Id, dto.Name);
        }

        // 2. Solana tokens of every issuer: known mints are refreshed, new ones wait for their RWA.
        int issuerFailures = await ReadIssuerTokensAsync(run, issuerDtos, ct).ConfigureAwait(false);

        // 3. RWA metadata (all tokenized RWAs)
        List<RwaMarketDto> markets = await ReadAllMarketsAsync(ct).ConfigureAwait(false);
        foreach (RwaMarketDto market in markets)
        {
            run.Markets.TryAdd(market.Id, market);
        }

        foreach (Rwa rwa in run.Rwas.Values)
        {
            RwaMarketDto? market = run.Markets.GetValueOrDefault(rwa.Id);
            if (market != null)
            {
                UpdateRwaFromMarket(rwa, market, run.Now);
            }
        }

        // 4. RWA of each new mint
        if (run.NewMints.Count > 0)
        {
            List<RwaCandidate> candidates = await ReadCandidatesAsync(run, ct).ConfigureAwait(false);
            if (firstRun)
            {
                await LinkByFullScanAsync(run, candidates, ct).ConfigureAwait(false);
            }
            else
            {
                await LinkByNameAsync(run, candidates, ct).ConfigureAwait(false);
            }
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        string message =
            $"{run.Refreshed + run.Linked} Solana tokens ({run.Linked} new); {run.NewMints.Count} new mints without RWA yet; " +
            $"{run.DetailsTried} RWA details ({run.DetailFailures} failed{(firstRun ? ", first run" : "")}); " +
            $"{issuerFailures} issuers failed; {markets.Count} tokenized RWAs.";

        // Partial data is kept, but the run is not a success: retried after the failure backoff.
        if (issuerDtos.Count > 0 && issuerFailures > issuerDtos.Count / 5)
        {
            throw new CoinGeckoException($"Catalog: too many issuer failures. {message}");
        }

        if (run.DetailsTried > 0 && run.DetailFailures > run.DetailsTried / 5)
        {
            throw new CoinGeckoException($"Catalog: too many RWA detail failures. {message}");
        }

        return new SyncJobResult(run.Refreshed + run.Linked, message);
    }

    /// <summary>Reads every issuer's tokens. Returns the number of issuers that failed.</summary>
    private async Task<int> ReadIssuerTokensAsync(CatalogRun run, IReadOnlyList<RwaIssuerDto> issuerDtos, CancellationToken ct)
    {
        int failures = 0;
        foreach (RwaIssuerDto issuerDto in issuerDtos)
        {
            RwaIssuerDetailDto? detail;
            try
            {
                detail = await _client.GetRwaIssuerAsync(issuerDto.Id, ct).ConfigureAwait(false);
            }
            catch (CoinGeckoException ex)
            {
                failures++;
                _logger.LogWarning("Catalog: issuer {Issuer} skipped: {Error}", issuerDto.Id, ex.Message);
                continue;
            }

            if (detail == null || detail.Tokens == null)
            {
                continue;
            }

            Issuer issuer = run.Issuers[issuerDto.Id];
            if (detail.Image != null && detail.Image.Small != null)
            {
                issuer.ImageUrl = detail.Image.Small;
            }

            foreach (RwaIssuerTokenDto dto in detail.Tokens)
            {
                string? mint = SolanaMint(dto.Platforms);
                if (mint == null)
                {
                    continue;
                }

                if (run.Tokens.TryGetValue(mint, out Token? known))
                {
                    RefreshToken(known, dto.Id, dto.Symbol, dto.Name, issuerDto.Id, run.Now);
                    run.Refreshed++;
                }
                else
                {
                    run.NewMints[mint] = new NewMint(dto, issuerDto.Id);
                }
            }
        }

        return failures;
    }

    /// <summary>
    /// Every RWA a new mint may belong to: the tokenized markets (with their market cap) plus <c>/rwas/list</c>,
    /// which also has the RWAs without market data (1 call).
    /// </summary>
    private async Task<List<RwaCandidate>> ReadCandidatesAsync(CatalogRun run, CancellationToken ct)
    {
        var candidates = new Dictionary<string, RwaCandidate>(StringComparer.Ordinal);
        foreach (RwaMarketDto market in run.Markets.Values)
        {
            double marketCap = market.TokenizedMarketData?.MarketCap ?? 0;
            candidates[market.Id] = new RwaCandidate(market.Id, marketCap, Words(market.Name));
        }

        try
        {
            IReadOnlyList<RwaListItemDto> list = await _client.GetRwaListAsync(ct).ConfigureAwait(false);
            foreach (RwaListItemDto item in list)
            {
                candidates.TryAdd(item.Id, new RwaCandidate(item.Id, 0, Words(item.Name)));
            }
        }
        catch (CoinGeckoException ex)
        {
            _logger.LogWarning("Catalog: /rwas/list unavailable, RWAs without market data are not searched: {Error}", ex.Message);
        }

        return candidates.Values.ToList();
    }

    /// <summary>First run: details every candidate, largest first, until every new mint is linked or the budget runs out.</summary>
    private async Task LinkByFullScanAsync(CatalogRun run, List<RwaCandidate> candidates, CancellationToken ct)
    {
        int budget = MaxRwaDetails();
        foreach (RwaCandidate candidate in candidates.OrderByDescending(c => c.MarketCap).ThenBy(c => c.Id, StringComparer.Ordinal))
        {
            if (run.NewMints.Count == 0)
            {
                return;
            }

            if (run.DetailsTried >= budget)
            {
                _logger.LogInformation("Catalog: RWA detail budget ({Budget}) reached; remaining new mints wait for the next run.", budget);
                return;
            }

            await DetailAndLinkAsync(run, candidate.Id, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Later runs: for each new mint, details the RWAs whose name shares the most words with the mint's name
    /// (at most <see cref="MaxCandidatesPerMint"/>). A mint without a matching name waits; nothing is scanned blindly.
    /// </summary>
    private async Task LinkByNameAsync(CatalogRun run, List<RwaCandidate> candidates, CancellationToken ct)
    {
        int budget = MaxRwaDetails();
        var detailed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string mint in run.NewMints.Keys.ToList())
        {
            NewMint? newMint = run.NewMints.GetValueOrDefault(mint);
            if (newMint == null)
            {
                continue; // linked meanwhile by the detail of another mint's RWA
            }

            HashSet<string> mintWords = Words(newMint.Token.Name);
            List<string> best = candidates
                .Select(c => new { c.Id, c.MarketCap, Score = c.Words.Count(w => mintWords.Contains(w)) })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.MarketCap)
                .Take(MaxCandidatesPerMint)
                .Select(x => x.Id)
                .ToList();

            foreach (string rwaId in best)
            {
                if (!run.NewMints.ContainsKey(mint))
                {
                    break;
                }

                if (run.DetailsTried >= budget)
                {
                    _logger.LogInformation("Catalog: RWA detail budget ({Budget}) reached; remaining new mints wait for the next run.", budget);
                    return;
                }

                if (detailed.Add(rwaId))
                {
                    await DetailAndLinkAsync(run, rwaId, ct).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Details one RWA and links every new mint it contains (whatever its issuer).</summary>
    private async Task DetailAndLinkAsync(CatalogRun run, string rwaId, CancellationToken ct)
    {
        run.DetailsTried++;
        RwaDetailDto? detail;
        try
        {
            detail = await _client.GetRwaAsync(rwaId, ct).ConfigureAwait(false);
        }
        catch (CoinGeckoException ex)
        {
            run.DetailFailures++;
            _logger.LogWarning("Catalog: RWA {Rwa} skipped: {Error}", rwaId, ex.Message);
            return;
        }

        if (detail == null || detail.Tokens == null)
        {
            return;
        }

        foreach (RwaTokenDto dto in detail.Tokens)
        {
            string? mint = SolanaMint(dto.Platforms);
            if (mint == null || !run.NewMints.TryGetValue(mint, out NewMint? newMint))
            {
                continue;
            }

            Rwa rwa = UpsertRwa(run, detail);
            var token = new Token
            {
                RwaId = rwa.Id,
                Chain = Chains.Solana,
                Address = mint,
                FirstSeenAtUtc = run.Now,
            };
            RefreshToken(token, newMint.Token.Id, newMint.Token.Symbol, newMint.Token.Name, newMint.IssuerId, run.Now);
            _db.Tokens.Add(token);
            run.Tokens[mint] = token;
            run.NewMints.Remove(mint);
            run.Linked++;
        }
    }

    private async Task<List<RwaMarketDto>> ReadAllMarketsAsync(CancellationToken ct)
    {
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

        return markets;
    }

    /// <summary>Max <c>/rwas/{id}</c> calls per run: the configured value, else 50 on Demo and no limit on Pro.</summary>
    private int MaxRwaDetails()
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

    /// <summary>Meaningful lower-case words of a name (3+ letters or digits, without <see cref="NoiseWords"/>).</summary>
    private static HashSet<string> Words(string? name)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(name))
        {
            return words;
        }

        var current = new System.Text.StringBuilder();
        foreach (char c in name + " ")
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(char.ToLowerInvariant(c));
                continue;
            }

            string word = current.ToString();
            current.Clear();
            if (word.Length >= 3 && !NoiseWords.Contains(word))
            {
                words.Add(word);
            }
        }

        return words;
    }

    /// <summary>The trimmed Solana mint of a token, or null when it is not on Solana.</summary>
    private static string? SolanaMint(IReadOnlyDictionary<string, string?>? platforms)
    {
        if (platforms == null)
        {
            return null;
        }

        string? mint = platforms.GetValueOrDefault(Chains.Solana)?.Trim();
        if (string.IsNullOrEmpty(mint))
        {
            return null;
        }

        return mint;
    }

    private static void RefreshToken(Token token, string coinId, string? symbol, string? name, string issuerId, DateTime now)
    {
        token.IssuerId = issuerId;
        token.CoinGeckoCoinId = coinId;
        token.Symbol = symbol;
        token.Name = name;
        token.LastSeenAtUtc = now;
    }

    private Rwa UpsertRwa(CatalogRun run, RwaDetailDto detail)
    {
        if (!run.Rwas.TryGetValue(detail.Id, out Rwa? rwa))
        {
            rwa = new Rwa { Id = detail.Id, Name = detail.Name, Symbol = detail.Symbol };
            run.Rwas[detail.Id] = rwa;
            _db.Rwas.Add(rwa);
        }

        rwa.Name = detail.Name;
        rwa.Symbol = detail.Symbol;
        rwa.UpdatedAtUtc = run.Now;
        RwaMarketDto? market = run.Markets.GetValueOrDefault(detail.Id);
        rwa.AssetType = detail.AssetType ?? market?.AssetType;
        rwa.ImageUrl = market?.Image ?? detail.Image?.Small;
        return rwa;
    }

    private static void UpdateRwaFromMarket(Rwa rwa, RwaMarketDto market, DateTime now)
    {
        rwa.Name = market.Name;
        rwa.Symbol = market.Symbol;
        if (market.AssetType != null)
        {
            rwa.AssetType = market.AssetType;
        }

        if (market.Image != null)
        {
            rwa.ImageUrl = market.Image;
        }

        rwa.UpdatedAtUtc = now;
    }

    private void UpsertIssuer(CatalogRun run, string id, string name)
    {
        if (!run.Issuers.TryGetValue(id, out Issuer? issuer))
        {
            issuer = new Issuer { Id = id, Name = name };
            run.Issuers[id] = issuer;
            _db.Issuers.Add(issuer);
        }

        issuer.Name = name;
        issuer.UpdatedAtUtc = run.Now;
    }

    /// <summary>A Solana mint seen at an issuer but not stored yet: its RWA is unknown.</summary>
    private sealed record NewMint(RwaIssuerTokenDto Token, string IssuerId);

    /// <summary>An RWA a new mint may belong to.</summary>
    private sealed record RwaCandidate(string Id, double MarketCap, HashSet<string> Words);

    /// <summary>State shared by the steps of one run.</summary>
    private sealed class CatalogRun
    {
        public CatalogRun(DateTime now)
        {
            Now = now;
        }

        public DateTime Now { get; }

        public Dictionary<string, Issuer> Issuers { get; set; } = new Dictionary<string, Issuer>();

        public Dictionary<string, Rwa> Rwas { get; set; } = new Dictionary<string, Rwa>();

        /// <summary>Known Solana tokens by mint.</summary>
        public Dictionary<string, Token> Tokens { get; set; } = new Dictionary<string, Token>(StringComparer.Ordinal);

        public Dictionary<string, RwaMarketDto> Markets { get; } = new Dictionary<string, RwaMarketDto>(StringComparer.Ordinal);

        public Dictionary<string, NewMint> NewMints { get; } = new Dictionary<string, NewMint>(StringComparer.Ordinal);

        public int Refreshed { get; set; }

        public int Linked { get; set; }

        public int DetailsTried { get; set; }

        public int DetailFailures { get; set; }
    }
}
