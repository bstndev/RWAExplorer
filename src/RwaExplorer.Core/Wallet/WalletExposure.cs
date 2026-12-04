using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Wallet;

/// <summary>One token balance of a wallet, as reported by the wallet balances API.</summary>
/// <param name="Mint">SPL mint of the token (base58, case-sensitive).</param>
/// <param name="Amount">Token amount (already divided by the decimals), when known.</param>
/// <param name="PriceUsd">Price reported with the balance, when known.</param>
/// <param name="ValueUsd">USD value reported with the balance, when known.</param>
public readonly record struct WalletHolding(
    string Mint,
    double? Amount,
    double? PriceUsd,
    double? ValueUsd,
    string? Symbol,
    string? Name);

/// <summary>A Solana RWA token of the catalog with its latest market state: what a held mint is matched against.</summary>
/// <param name="Mint">SPL mint of the token (<see cref="Token.Address"/>).</param>
/// <param name="PriceUsd">Reference price of the latest snapshot, when known.</param>
/// <param name="LiquidityUsd">Total DEX liquidity of the token on Solana, when known.</param>
public readonly record struct WalletRwaToken(
    int TokenId,
    string Mint,
    string? Symbol,
    string? Name,
    string RwaId,
    string? RwaName,
    string? RwaSymbol,
    string? AssetType,
    string? IssuerId,
    string? IssuerName,
    double? PriceUsd,
    double? LiquidityUsd,
    LiquidityClass LiquidityClass);

/// <summary>Where the USD value of a position comes from.</summary>
public enum PositionValueSource
{
    /// <summary>No value: neither a reference price nor a value from the wallet API.</summary>
    None = 0,
    /// <summary>Amount × reference price of the latest snapshot (preferred: same price as the rest of the app).</summary>
    ReferencePrice = 1,
    /// <summary>USD value reported by the wallet balances API (fallback).</summary>
    WalletApi = 2,
}

/// <summary>An RWA token held by the wallet.</summary>
/// <param name="PriceUsd">Reference price used for the value; null when the value comes from the wallet API or is unknown.</param>
/// <param name="PoolLiquidityShare">
/// Position value / DEX liquidity of the token, as a fraction (0.05 = 5 %): how large the position is against the pools
/// it would be sold into. Null when the value or the liquidity is unknown, or the liquidity is 0.
/// </param>
public sealed record WalletRwaPosition(
    int TokenId,
    string Mint,
    string? Symbol,
    string? Name,
    string RwaId,
    string? RwaName,
    string? RwaSymbol,
    string? AssetType,
    string? IssuerId,
    string? IssuerName,
    double? Amount,
    double? PriceUsd,
    double? ValueUsd,
    PositionValueSource ValueSource,
    double? LiquidityUsd,
    LiquidityClass LiquidityClass,
    double? PoolLiquidityShare);

/// <summary>RWA positions grouped by asset type or by issuer.</summary>
/// <param name="Key">Asset type or issuer id; <see cref="WalletExposureService.UnknownKey"/> when missing.</param>
/// <param name="Name">Display name (issuer name), when known.</param>
/// <param name="ValueUsd">Sum of the known position values; null when none is known.</param>
/// <param name="Share">Part of the wallet's RWA value (0 to 1); null when either value is unknown.</param>
public sealed record WalletGroup(string Key, string? Name, int PositionCount, double? ValueUsd, double? Share);

/// <summary>A held token that is not a known Solana RWA.</summary>
public sealed record WalletOtherToken(string Mint, string? Symbol, string? Name, double? Amount, double? ValueUsd);

/// <summary>Held tokens that are not known Solana RWAs, folded into one line.</summary>
/// <param name="ValueUsd">Sum of the known values; null when none is known.</param>
/// <param name="WithoutValueCount">Tokens whose value is unknown (left out of <paramref name="ValueUsd"/>).</param>
/// <param name="SmallCount">
/// Tokens not listed because their value is unknown or below <see cref="WalletExposureService.SmallBalanceUsd"/>.
/// </param>
/// <param name="Top">The largest ones worth at least <see cref="WalletExposureService.SmallBalanceUsd"/>, by value.</param>
public sealed record WalletOtherTokens(
    int Count,
    double? ValueUsd,
    int WithoutValueCount,
    int SmallCount,
    IReadOnlyList<WalletOtherToken> Top);

/// <summary>RWA exposure of one wallet. Computed on request; never stored.</summary>
/// <param name="Positions">RWA positions, largest value first, then by mint.</param>
/// <param name="RwaValueUsd">Sum of the known position values: 0 when the wallet holds no RWA, null when no position has a value.</param>
/// <param name="PositionsWithoutValue">Positions left out of <paramref name="RwaValueUsd"/> (value unknown).</param>
/// <param name="WalletValueUsd">RWA value + value of the other tokens, from known values only; null when nothing has a value.</param>
/// <param name="RwaShare">RWA value / wallet value (0 to 1); null when either is unknown or the wallet value is 0.</param>
public sealed record WalletExposure(
    IReadOnlyList<WalletRwaPosition> Positions,
    int RwaCount,
    int IssuerCount,
    int TokenCount,
    double? RwaValueUsd,
    int PositionsWithoutValue,
    double? WalletValueUsd,
    double? RwaShare,
    IReadOnlyList<WalletGroup> ByAssetType,
    IReadOnlyList<WalletGroup> ByIssuer,
    WalletOtherTokens OtherTokens)
{
    /// <summary>True when the balance list was cut after the maximum number of pages: totals may be incomplete.</summary>
    public bool BalancesTruncated { get; init; }

    public bool HoldsRwa
    {
        get { return Positions.Count > 0; }
    }
}
