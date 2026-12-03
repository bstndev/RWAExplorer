namespace RwaExplorer.Core.Domain;

/// <summary>Where the reference price used to value a token comes from (see docs/methodology).</summary>
public enum ReferencePriceSource
{
    None = 0,
    /// <summary>CoinGecko aggregated coin price (/coins/markets) — preferred.</summary>
    Coin = 1,
    /// <summary>Aggregated tokenized price of the underlying RWA (/rwas/markets).</summary>
    Rwa = 2,
    /// <summary>Onchain DEX price — fallback only when liquidity is high enough.</summary>
    Onchain = 3,
}

/// <summary>How trustworthy the Solana tokenized value of a token is.</summary>
public enum ValueStatus
{
    NoData = 0,
    /// <summary>Solana supply × reference price, within the coin's global market cap.</summary>
    Ok = 1,
    /// <summary>Solana supply × reference price exceeded the global market cap: capped to it.</summary>
    Capped = 2,
    /// <summary>No global market cap to cross-check: excluded from totals.</summary>
    Unverified = 3,
}

/// <summary>Liquidity class of a token on Solana DEXs.</summary>
public enum LiquidityClass
{
    NoData = 0,
    Tradable = 1,
    Thin = 2,
    Illiquid = 3,
}
