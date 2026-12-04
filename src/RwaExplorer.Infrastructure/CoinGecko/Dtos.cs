// DTOs mirror the CoinGecko payloads observed in the data POC (see tests/Fixtures).
// Only the fields the app uses are declared; unknown fields are ignored.

using System.Text.Json.Serialization;

namespace RwaExplorer.Infrastructure.CoinGecko;

// ───────────── /rwas/* ─────────────

public sealed record RwaIssuerDto(string Id, string Name);

/// <summary>
/// /rwas/issuers/{id}: every token of the issuer, all chains. A token carries no link to its RWA:
/// that link only comes from /rwas/{id}.
/// </summary>
public sealed record RwaIssuerDetailDto(
    string Id,
    string Name,
    RwaImageDto? Image,
    IReadOnlyList<RwaIssuerTokenDto>? Tokens);

/// <summary>A token of an issuer; <see cref="Platforms"/> maps chain id → contract address (Solana: mint).</summary>
public sealed record RwaIssuerTokenDto(
    string Id,
    string? Symbol,
    string? Name,
    IReadOnlyDictionary<string, string?>? Platforms);

public sealed record RwaListItemDto(string Id, string Symbol, string Name, string? AssetType);

public sealed record RwaMarketDto(
    string Id,
    string Symbol,
    string Name,
    string? AssetType,
    string? Image,
    TokenizedMarketDataDto? TokenizedMarketData);

public sealed record TokenizedMarketDataDto(
    double? CurrentPrice,
    double? MarketCap,
    double? TotalVolume,
    [property: JsonPropertyName("price_change_percentage_24h")] double? PriceChangePercentage24h,
    DateTime? LastUpdated);

public sealed record RwaDetailDto(
    string Id,
    string Symbol,
    string Name,
    string? AssetType,
    RwaImageDto? Image,
    IReadOnlyList<RwaTokenDto>? Tokens);

public sealed record RwaImageDto(string? Thumb, string? Small, string? Large);

/// <summary>A token of an RWA; <see cref="Platforms"/> maps chain id → contract address (Solana: mint).</summary>
public sealed record RwaTokenDto(
    string Id,
    string? Symbol,
    string? Name,
    IReadOnlyDictionary<string, string?>? Platforms,
    IssuerDetailsDto? IssuerDetails);

public sealed record IssuerDetailsDto(string? Id, string? Name);

public sealed record RwaTickersDto(string? Name, IReadOnlyList<TickerDto>? Tickers);

public sealed record TickerDto(
    string? Base,
    string? Target,
    TickerMarketDto? Market,
    double? Last,
    double? Volume,
    IReadOnlyDictionary<string, double?>? ConvertedVolume,
    double? BidAskSpreadPercentage,
    double? CostToMoveUpUsd,
    double? CostToMoveDownUsd,
    bool? IsAnomaly,
    bool? IsStale,
    DateTime? LastTradedAt,
    string? CoinId);

public sealed record TickerMarketDto(string? Name, string? Identifier);

// ───────────── /coins/* ─────────────

public sealed record CoinMarketDto(
    string Id,
    string? Symbol,
    string? Name,
    string? Image,
    double? CurrentPrice,
    double? MarketCap,
    double? TotalVolume,
    [property: JsonPropertyName("price_change_percentage_24h")] double? PriceChangePercentage24h,
    double? CirculatingSupply,
    double? TotalSupply,
    DateTime? LastUpdated);

/// <summary>Time series as [unix ms, value] pairs.</summary>
public sealed record MarketChartDto(
    IReadOnlyList<double[]>? Prices,
    IReadOnlyList<double[]>? MarketCaps,
    IReadOnlyList<double[]>? TotalVolumes);

// ───────────── /onchain/* (JSON:API envelope) ─────────────

public sealed record OnchainEnvelope<T>(IReadOnlyList<OnchainResource<T>>? Data);

public sealed record OnchainResource<T>(string? Id, string? Type, T? Attributes);

public sealed record OnchainTokenDto(
    string Address,
    string? Name,
    string? Symbol,
    int? Decimals,
    string? ImageUrl,
    string? CoingeckoCoinId,
    double? NormalizedTotalSupply,
    double? PriceUsd,
    double? FdvUsd,
    double? MarketCapUsd,
    double? TotalReserveInUsd,
    OnchainVolumeDto? VolumeUsd);

public sealed record OnchainVolumeDto(double? H24);

public sealed record OnchainPoolDto(
    string? Address,
    string? Name,
    double? BaseTokenPriceUsd,
    double? ReserveInUsd,
    OnchainVolumeDto? VolumeUsd,
    DateTime? PoolCreatedAt);

// ───────────── /onchain/wallets/{address}/balances (Analyst+) ─────────────

public sealed record WalletBalancesEnvelope(WalletBalancesResource? Data);

public sealed record WalletBalancesResource(WalletBalancesDto? Attributes);

public sealed record WalletBalancesDto(
    string? WalletAddress,
    double? TotalValueUsd,
    IReadOnlyList<WalletBalanceDto>? Balances);

public sealed record WalletBalanceDto(
    string? Network,
    string? Address,
    string? TokenType,
    string? Name,
    string? Symbol,
    int? Decimals,
    string? CoingeckoCoinId,
    double? Balance,
    double? PriceUsd,
    double? ValueUsd,
    double? H24PriceChangePercentage,
    double? TotalReserveInUsd);
