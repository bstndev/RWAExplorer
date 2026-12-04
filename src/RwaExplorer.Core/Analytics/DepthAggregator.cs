namespace RwaExplorer.Core.Analytics;

/// <summary>One ticker of an RWA, as listed by the market data source: a CEX pair or a DEX pool, on any chain.</summary>
/// <param name="Base">Traded asset: a symbol on a CEX (<c>NVDAX</c>), a contract address on a DEX (upper-cased).</param>
/// <param name="Target">Quote asset, in the same format as <paramref name="Base"/>.</param>
/// <param name="MarketName">Exchange name (Raydium (CLMM), Meteora, Binance…).</param>
/// <param name="MarketId">Exchange identifier (raydium-clmm, meteora, binance…).</param>
/// <param name="CostToMoveUp2PctUsd">USD needed to push the price up by 2%.</param>
/// <param name="CostToMoveDown2PctUsd">USD needed to push the price down by 2%.</param>
/// <param name="VolumeUsd">24h volume in USD.</param>
public readonly record struct DepthTicker(
    string? Base,
    string? Target,
    string? MarketName,
    string? MarketId,
    double? CostToMoveUp2PctUsd,
    double? CostToMoveDown2PctUsd,
    double? VolumeUsd,
    bool IsStale,
    bool IsAnomaly);

/// <summary>A Solana token of the RWA whose depth is wanted.</summary>
/// <param name="Mint">SPL mint address, in its original case.</param>
public readonly record struct DepthTokenInput(int TokenId, string Mint);

/// <summary>Depth of one DEX pool of a token. Unknown or zero costs are null.</summary>
/// <param name="QuoteAddress">Mint of the asset the token is paired with (USDC, SOL, another token…).</param>
public readonly record struct PoolDepth(
    string? MarketName,
    string? MarketId,
    string? QuoteAddress,
    double? CostToMoveUp2PctUsd,
    double? CostToMoveDown2PctUsd,
    double? VolumeUsd,
    bool IsStale,
    bool IsAnomaly)
{
    /// <summary>Stale or anomalous pools are shown but never enter the token totals.</summary>
    public bool Counted
    {
        get { return !IsStale && !IsAnomaly; }
    }
}

/// <summary>Aggregated depth of one Solana token over its DEX pools.</summary>
/// <param name="CostToMoveUp2PctUsd">Sum over the counted pools; null when no counted pool has a known cost.</param>
/// <param name="CostToMoveDown2PctUsd">Sum over the counted pools; null when no counted pool has a known cost.</param>
/// <param name="PoolCount">Every pool found for the token, stale and anomalous ones included.</param>
/// <param name="CountedPoolCount">Pools neither stale nor anomalous.</param>
/// <param name="Pools">Every pool found, largest volume first.</param>
public sealed record TokenDepthResult(
    int TokenId,
    double? CostToMoveUp2PctUsd,
    double? CostToMoveDown2PctUsd,
    int PoolCount,
    int CountedPoolCount,
    IReadOnlyList<PoolDepth> Pools);

/// <summary>
/// Market depth (cost to move the price by ±2%) of the Solana tokens of one RWA, from the RWA's tickers. Pure.
/// <list type="bullet">
/// <item>A ticker belongs to a token when its base is the token's mint, ignoring case (DEX tickers come back
/// upper-cased). CEX tickers have a symbol as base and never match; neither do pools of other chains.</item>
/// <item>The exchange is not used to recognise Solana pools: new DEXs appear all the time.</item>
/// <item>A cost of 0, negative, NaN or infinite is unknown (null), never 0.</item>
/// <item>A token's depth is the sum over its pools that are neither stale nor anomalous: the cost to move every
/// pool at once, which is what arbitrage does to the token's price.</item>
/// </list>
/// </summary>
public static class DepthAggregator
{
    /// <summary>One result per input token, in input order; a token without any pool has null costs.</summary>
    public static IReadOnlyList<TokenDepthResult> Aggregate(IEnumerable<DepthTicker> tickers, IReadOnlyList<DepthTokenInput> tokens)
    {
        ArgumentNullException.ThrowIfNull(tickers);
        ArgumentNullException.ThrowIfNull(tokens);

        // Mint → token. Two mints equal but for case would make a ticker ambiguous: such tickers are skipped.
        var tokenByMint = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var ambiguousMints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var poolsByToken = new Dictionary<int, List<PoolDepth>>();
        foreach (DepthTokenInput token in tokens)
        {
            poolsByToken[token.TokenId] = new List<PoolDepth>();
            if (string.IsNullOrWhiteSpace(token.Mint))
            {
                continue;
            }

            if (tokenByMint.TryGetValue(token.Mint, out int existing) && existing != token.TokenId)
            {
                ambiguousMints.Add(token.Mint);
            }

            tokenByMint[token.Mint] = token.TokenId;
        }

        foreach (DepthTicker ticker in tickers)
        {
            if (string.IsNullOrWhiteSpace(ticker.Base) || ambiguousMints.Contains(ticker.Base))
            {
                continue;
            }

            if (!tokenByMint.TryGetValue(ticker.Base, out int tokenId))
            {
                continue;
            }

            var pool = new PoolDepth(
                ticker.MarketName,
                ticker.MarketId,
                ticker.Target,
                KnownCost(ticker.CostToMoveUp2PctUsd),
                KnownCost(ticker.CostToMoveDown2PctUsd),
                KnownVolume(ticker.VolumeUsd),
                ticker.IsStale,
                ticker.IsAnomaly);
            poolsByToken[tokenId].Add(pool);
        }

        var results = new List<TokenDepthResult>();
        foreach (DepthTokenInput token in tokens)
        {
            List<PoolDepth> pools = poolsByToken[token.TokenId]
                .OrderByDescending(p => p.VolumeUsd ?? -1)
                .ToList();
            List<PoolDepth> counted = pools.Where(p => p.Counted).ToList();
            double? up = SumKnown(counted.Select(p => p.CostToMoveUp2PctUsd));
            double? down = SumKnown(counted.Select(p => p.CostToMoveDown2PctUsd));
            results.Add(new TokenDepthResult(token.TokenId, up, down, pools.Count, counted.Count, pools));
        }

        return results;
    }

    /// <summary>A cost is only known when strictly positive and finite: 0 means the source had nothing.</summary>
    private static double? KnownCost(double? value)
    {
        if (value == null || !double.IsFinite(value.Value) || value.Value <= 0)
        {
            return null;
        }

        return value.Value;
    }

    private static double? KnownVolume(double? value)
    {
        if (value == null || !double.IsFinite(value.Value) || value.Value < 0)
        {
            return null;
        }

        return value.Value;
    }

    /// <summary>Sum of the known values; null when none is known.</summary>
    private static double? SumKnown(IEnumerable<double?> values)
    {
        double? sum = null;
        foreach (double? value in values)
        {
            if (value == null)
            {
                continue;
            }

            sum = (sum ?? 0) + value.Value;
        }

        return sum;
    }
}
