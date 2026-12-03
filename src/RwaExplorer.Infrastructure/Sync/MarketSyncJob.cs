using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// "What is it worth, and can you trade it, right now?" — for every known Solana token: onchain supply, price,
/// liquidity and volume, CoinGecko reference price and global market cap → valuation + liquidity class →
/// a <see cref="TokenSnapshot"/>. Cost: 1 call per 50 mints + 1 per 250 coins (≈ 36 for ~1,400 Solana tokens).
/// </summary>
public sealed class MarketSyncJob : ISyncJob
{
    public const string JobName = "market";

    private readonly ICoinGeckoClient _client;
    private readonly AppDbContext _db;
    private readonly IOptions<SyncOptions> _options;
    private readonly IOptions<CoinGeckoOptions> _coinGeckoOptions;
    private readonly TimeProvider _time;
    private readonly ILogger<MarketSyncJob> _logger;

    public MarketSyncJob(
        ICoinGeckoClient client,
        AppDbContext db,
        IOptions<SyncOptions> options,
        IOptions<CoinGeckoOptions> coinGeckoOptions,
        TimeProvider time,
        ILogger<MarketSyncJob> logger)
    {
        _client = client;
        _db = db;
        _options = options;
        _coinGeckoOptions = coinGeckoOptions;
        _time = time;
        _logger = logger;
    }

    public string Name
    {
        get { return JobName; }
    }

    public TimeSpan Interval
    {
        get { return TimeSpan.FromMinutes(_options.Value.MarketIntervalMinutes); }
    }

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;
        DateTime cutoff = now.AddDays(-_options.Value.TokenStaleDays);

        // Anonymous type: "var" is required here.
        var tokens = await _db.Tokens.AsNoTracking()
            .Where(t => t.Chain == Chains.Solana && t.LastSeenAtUtc >= cutoff)
            .Select(t => new { t.Id, t.Address, t.CoinGeckoCoinId, t.RwaId })
            .ToListAsync(ct).ConfigureAwait(false);

        if (tokens.Count == 0)
        {
            return SyncJobResult.NotReady("No Solana tokens yet: run the catalog job first.");
        }

        // 1. Onchain data per mint (supply, DEX price, liquidity, volume)
        var onchain = new Dictionary<string, OnchainTokenDto>(StringComparer.Ordinal);
        int failedBatches = 0;
        IEnumerable<string[]> mintBatches = tokens.Select(t => t.Address).Distinct().Chunk(_coinGeckoOptions.Value.OnchainBatchSize);
        foreach (string[] batch in mintBatches)
        {
            try
            {
                IReadOnlyList<OnchainTokenDto> dtos = await _client.GetSolanaTokensAsync(batch, ct).ConfigureAwait(false);
                foreach (OnchainTokenDto dto in dtos)
                {
                    onchain[dto.Address] = dto;
                }
            }
            catch (CoinGeckoException ex)
            {
                failedBatches++;
                _logger.LogWarning("Market: onchain batch failed: {Error}", ex.Message);
            }
        }

        if (onchain.Count == 0)
        {
            throw new CoinGeckoException($"Market: no onchain data returned ({failedBatches} failed batches).");
        }

        // 2. Reference prices and global market caps (CoinGecko coins)
        var coins = new Dictionary<string, CoinMarketDto>(StringComparer.Ordinal);
        IEnumerable<string[]> coinBatches = tokens.Select(t => t.CoinGeckoCoinId).OfType<string>().Distinct().Chunk(250);
        foreach (string[] batch in coinBatches)
        {
            try
            {
                IReadOnlyList<CoinMarketDto> markets = await _client.GetCoinMarketsAsync(batch, ct).ConfigureAwait(false);
                foreach (CoinMarketDto coin in markets)
                {
                    coins[coin.Id] = coin;
                }
            }
            catch (CoinGeckoException ex)
            {
                _logger.LogWarning("Market: coins/markets batch failed: {Error}", ex.Message);
            }
        }

        // 3. Fallback reference: aggregated tokenized price of the RWA, only where the coin price is missing
        var rwaPrices = new Dictionary<string, double?>(StringComparer.Ordinal);
        List<string> needRwaPrice = tokens
            .Where(t => !HasCoinPrice(coins, t.CoinGeckoCoinId))
            .Select(t => t.RwaId)
            .Distinct()
            .Take(250)
            .ToList();
        if (needRwaPrice.Count > 0)
        {
            try
            {
                IReadOnlyList<RwaMarketDto> markets = await _client.GetRwaMarketsByIdsAsync(needRwaPrice, ct).ConfigureAwait(false);
                foreach (RwaMarketDto market in markets)
                {
                    rwaPrices[market.Id] = market.TokenizedMarketData?.CurrentPrice;
                }
            }
            catch (CoinGeckoException ex)
            {
                _logger.LogWarning("Market: rwas/markets fallback failed: {Error}", ex.Message);
            }
        }

        // 4. Valuation + liquidity class → snapshot. Never write an empty snapshot.
        int written = 0;
        int skipped = 0;
        foreach (var token in tokens)
        {
            if (!onchain.TryGetValue(token.Address, out OnchainTokenDto? o))
            {
                skipped++;
                continue;
            }

            CoinMarketDto? coin = null;
            if (token.CoinGeckoCoinId != null)
            {
                coin = coins.GetValueOrDefault(token.CoinGeckoCoinId);
            }

            var input = new ValuationInput(
                SolanaSupply: o.NormalizedTotalSupply,
                OnchainPriceUsd: o.PriceUsd,
                LiquidityUsd: o.TotalReserveInUsd,
                CoinPriceUsd: coin?.CurrentPrice,
                CoinMarketCapUsd: coin?.MarketCap,
                RwaPriceUsd: rwaPrices.GetValueOrDefault(token.RwaId));
            ValuationResult valuation = ValuationService.Value(input);
            LiquidityAssessment liquidity = LiquidityClassifier.Classify(o.TotalReserveInUsd, o.VolumeUsd?.H24, valuation.TrustedValueUsd);

            _db.TokenSnapshots.Add(new TokenSnapshot
            {
                TokenId = token.Id,
                AtUtc = now,
                OnchainPriceUsd = o.PriceUsd,
                SolanaSupply = o.NormalizedTotalSupply,
                ReferencePriceUsd = valuation.ReferencePriceUsd,
                ReferencePriceSource = valuation.ReferencePriceSource,
                CoinMarketCapUsd = coin?.MarketCap,
                LiquidityUsd = o.TotalReserveInUsd,
                Volume24hUsd = o.VolumeUsd?.H24,
                PriceChange24hPct = coin?.PriceChangePercentage24h,
                SolanaValueUsd = valuation.SolanaValueUsd,
                ValueStatus = valuation.Status,
                LiquidityRatio = liquidity.Ratio,
                LiquidityClass = liquidity.Class,
                PriceAnomaly = valuation.PriceAnomaly,
            });
            written++;
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new SyncJobResult(written,
            $"{written} snapshots; {skipped} tokens without onchain data; {failedBatches} failed onchain batches.");
    }

    /// <summary>True when CoinGecko returned a positive price for the token's coin.</summary>
    private static bool HasCoinPrice(Dictionary<string, CoinMarketDto> coins, string? coinId)
    {
        if (coinId == null)
        {
            return false;
        }

        CoinMarketDto? coin = coins.GetValueOrDefault(coinId);
        if (coin == null || coin.CurrentPrice == null)
        {
            return false;
        }

        return coin.CurrentPrice.Value > 0;
    }
}
