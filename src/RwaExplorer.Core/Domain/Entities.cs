namespace RwaExplorer.Core.Domain;

/// <summary>Well-known chain identifiers (CoinGecko asset platform ids).</summary>
public static class Chains
{
    public const string Solana = "solana";
}

/// <summary>Entity issuing tokenized assets (xStocks, Ondo, Backpack Securities…).</summary>
public sealed class Issuer
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public string? ImageUrl { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Underlying real-world asset (NVIDIA, Gold, S&amp;P 500 ETF…) = a CoinGecko /rwas id.</summary>
public sealed class Rwa
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string Symbol { get; set; }
    /// <summary>CoinGecko asset_type: stock, etf, commodity…</summary>
    public string? AssetType { get; set; }
    public string? ImageUrl { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<Token> Tokens { get; set; } = new List<Token>();
}

/// <summary>A tokenized version of an RWA on one chain: (Chain, Address) is unique.</summary>
public sealed class Token
{
    public int Id { get; set; }
    public required string RwaId { get; set; }
    public string? IssuerId { get; set; }
    public required string Chain { get; set; }
    /// <summary>Contract address; the SPL mint on Solana.</summary>
    public required string Address { get; set; }
    public string? CoinGeckoCoinId { get; set; }
    public string? Symbol { get; set; }
    public string? Name { get; set; }
    public DateTime FirstSeenAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }

    public Rwa? Rwa { get; set; }
    public Issuer? Issuer { get; set; }
}

/// <summary>Market state of a Solana token at a point in time (raw inputs + computed analytics).</summary>
public sealed class TokenSnapshot
{
    public int TokenId { get; set; }
    public DateTime AtUtc { get; set; }

    // Raw inputs
    public double? OnchainPriceUsd { get; set; }
    public double? SolanaSupply { get; set; }
    public double? ReferencePriceUsd { get; set; }
    public ReferencePriceSource ReferencePriceSource { get; set; }
    public double? CoinMarketCapUsd { get; set; }
    public double? LiquidityUsd { get; set; }
    public double? Volume24hUsd { get; set; }
    public double? PriceChange24hPct { get; set; }

    // Computed analytics (see RwaExplorer.Core analytics services)
    public double? SolanaValueUsd { get; set; }
    public ValueStatus ValueStatus { get; set; }
    public double? LiquidityRatio { get; set; }
    public LiquidityClass LiquidityClass { get; set; }
    public bool PriceAnomaly { get; set; }

    public Token? Token { get; set; }
}

/// <summary>
/// Latest market depth of a Solana token, from the CoinGecko tickers of its RWA (Analyst plan).
/// One row per token, replaced on each refresh: no history.
/// </summary>
public sealed class TokenDepth
{
    public int TokenId { get; set; }
    public DateTime FetchedAtUtc { get; set; }
    /// <summary>Sum over the pools that are neither stale nor anomalous; null when unknown (never 0).</summary>
    public double? CostToMoveUp2PctUsd { get; set; }
    /// <summary>Sum over the pools that are neither stale nor anomalous; null when unknown (never 0).</summary>
    public double? CostToMoveDown2PctUsd { get; set; }
    /// <summary>DEX pools found for the token, stale and anomalous ones included.</summary>
    public int PoolCount { get; set; }
    /// <summary>Pools that enter the totals (neither stale nor anomalous).</summary>
    public int CountedPoolCount { get; set; }

    public Token? Token { get; set; }
    public List<TokenDepthPool> Pools { get; set; } = new List<TokenDepthPool>();
}

/// <summary>
/// Depth of one DEX pool of a token, as of <see cref="TokenDepth.FetchedAtUtc"/>. The tickers carry no pool
/// address: a pool is described by its DEX and the mint it is paired with (several pools can share both).
/// </summary>
public sealed class TokenDepthPool
{
    public int Id { get; set; }
    public int TokenId { get; set; }
    /// <summary>DEX name (Raydium (CLMM), Meteora, Orca…).</summary>
    public string? MarketName { get; set; }
    /// <summary>CoinGecko exchange id (raydium-clmm, meteora…).</summary>
    public string? MarketId { get; set; }
    /// <summary>Mint of the asset the token is paired with (USDC, SOL…), upper-cased as returned by CoinGecko.</summary>
    public string? QuoteAddress { get; set; }
    public double? CostToMoveUp2PctUsd { get; set; }
    public double? CostToMoveDown2PctUsd { get; set; }
    public double? Volume24hUsd { get; set; }
    public bool IsStale { get; set; }
    public bool IsAnomaly { get; set; }

    public TokenDepth? Depth { get; set; }
}

/// <summary>Persisted state of a background sync job: lets the scheduler know whether a job is due,
/// so restarting the app never triggers extra API calls.</summary>
public sealed class SyncState
{
    public required string JobName { get; set; }
    public DateTime? LastStartedAtUtc { get; set; }
    public DateTime? LastSucceededAtUtc { get; set; }
    public DateTime? LastFailedAtUtc { get; set; }
    public long LastDurationMs { get; set; }
    public int LastApiCalls { get; set; }
    public int LastItemCount { get; set; }
    public string? LastMessage { get; set; }
}

/// <summary>Frozen daily "Solana RWA Pulse" report (permalink content).</summary>
public sealed class PulseReport
{
    public DateOnly Date { get; set; }
    public required string PayloadJson { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
