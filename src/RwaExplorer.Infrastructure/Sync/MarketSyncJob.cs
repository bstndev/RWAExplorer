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
/// a <see cref="TokenSnapshot"/>. Cost: ~5–8 calls per run.
/// </summary>
public sealed class MarketSyncJob(
    ICoinGeckoClient client,
    AppDbContext db,
    IOptions<SyncOptions> options,
    IOptions<CoinGeckoOptions> coinGeckoOptions,
    TimeProvider time,
    ILogger<MarketSyncJob> logger) : ISyncJob
{
    public const string JobName = "market";

    public string Name => JobName;

    public TimeSpan Interval => TimeSpan.FromMinutes(options.Value.MarketIntervalMinutes);

    public async Task<SyncJobResult> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-options.Value.TokenStaleDays);

        var tokens = await db.Tokens.AsNoTracking()
            .Where(t => t.Chain == Chains.Solana && t.LastSeenAtUtc >= cutoff)
            .Select(t => new { t.Id, t.Address, t.CoinGeckoCoinId, t.RwaId })
            .ToListAsync(ct).ConfigureAwait(false);

        if (tokens.Count == 0)
        {
            return SyncJobResult.NotReady("No Solana tokens yet: run the catalog job first.");
        }

        // 1. Onchain data per mint (supply, DEX price, liquidity, volume)
        var onchain = new Dictionary<string, OnchainTokenDto>(StringComparer.Ordinal);
        var failedBatches = 0;
        foreach (var batch in tokens.Select(t => t.Address).Distinct().Chunk(coinGeckoOptions.Value.OnchainBatchSize))
        {
            try
            {
                foreach (var dto in await client.GetSolanaTokensAsync(batch, ct).ConfigureAwait(false))
                {
                    onchain[dto.Address] = dto;
                }
            }
            catch (CoinGeckoException ex)
            {
                failedBatches++;
                logger.LogWarning("Market: onchain batch failed: {Error}", ex.Message);
            }
        }

        if (onchain.Count == 0)
        {
            throw new CoinGeckoException($"Market: no onchain data returned ({failedBatches} failed batches).");
        }

        // 2. Reference prices and global market caps (CoinGecko coins)
        var coins = new Dictionary<string, CoinMarketDto>(StringComparer.Ordinal);
        foreach (var batch in tokens.Select(t => t.CoinGeckoCoinId).OfType<string>().Distinct().Chunk(250))
        {
            try
            {
                foreach (var coin in await client.GetCoinMarketsAsync(batch, ct).ConfigureAwait(false))
                {
                    coins[coin.Id] = coin;
                }
            }
            catch (CoinGeckoException ex)
            {
                logger.LogWarning("Market: coins/markets batch failed: {Error}", ex.Message);
            }
        }

        // 3. Fallback reference: aggregated tokenized price of the RWA, only where the coin price is missing
        var rwaPrices = new Dictionary<string, double?>(StringComparer.Ordinal);
        var needRwaPrice = tokens
            .Where(t => t.CoinGeckoCoinId is null || coins.GetValueOrDefault(t.CoinGeckoCoinId)?.CurrentPrice is not > 0)
            .Select(t => t.RwaId).Distinct().Take(250).ToList();
        if (needRwaPrice.Count > 0)
        {
            try
            {
                foreach (var market in await client.GetRwaMarketsByIdsAsync(needRwaPrice, ct).ConfigureAwait(false))
                {
                    rwaPrices[market.Id] = market.TokenizedMarketData?.CurrentPrice;
                }
            }
            catch (CoinGeckoException ex)
            {
                logger.LogWarning("Market: rwas/markets fallback failed: {Error}", ex.Message);
            }
        }

        // 4. Valuation + liquidity class → snapshot. Never write an empty snapshot (T3.5).
        int written = 0, skipped = 0;
        foreach (var token in tokens)
        {
            if (!onchain.TryGetValue(token.Address, out var o))
            {
                skipped++;
                continue;
            }

            var coin = token.CoinGeckoCoinId is null ? null : coins.GetValueOrDefault(token.CoinGeckoCoinId);
            var valuation = ValuationService.Value(new ValuationInput(
                SolanaSupply: o.NormalizedTotalSupply,
                OnchainPriceUsd: o.PriceUsd,
                LiquidityUsd: o.TotalReserveInUsd,
                CoinPriceUsd: coin?.CurrentPrice,
                CoinMarketCapUsd: coin?.MarketCap,
                RwaPriceUsd: rwaPrices.GetValueOrDefault(token.RwaId)));
            var liquidity = LiquidityClassifier.Classify(o.TotalReserveInUsd, o.VolumeUsd?.H24, valuation.TrustedValueUsd);

            db.TokenSnapshots.Add(new TokenSnapshot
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

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new SyncJobResult(written,
            $"{written} snapshots; {skipped} tokens without onchain data; {failedBatches} failed onchain batches.");
    }
}
