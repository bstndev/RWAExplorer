using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

/// <summary>Builder of token rows for the dashboard tests.</summary>
internal static class TokenTestData
{
    public static readonly DateTime Now = new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A token first seen long ago, with a verified value and Thin liquidity unless told otherwise.</summary>
    public static TokenStateRow Token(
        int id,
        string rwa = "nvidia",
        string symbol = "TOK",
        double? value = 1_000,
        ValueStatus status = ValueStatus.Ok,
        double? liquidity = 10_000,
        LiquidityClass cls = LiquidityClass.Thin,
        double? change24h = null,
        double? onchainPrice = null,
        DateTime? firstSeen = null)
    {
        return new TokenStateRow
        {
            TokenId = id,
            Mint = "Mint" + id,
            Symbol = symbol,
            RwaId = rwa,
            RwaName = rwa.ToUpperInvariant(),
            RwaSymbol = rwa,
            AssetType = "stock",
            IssuerId = "issuer" + id,
            SolanaValueUsd = value,
            ValueStatus = status,
            LiquidityUsd = liquidity,
            LiquidityClass = cls,
            PriceChange24hPct = change24h,
            OnchainPriceUsd = onchainPrice,
            FirstSeenAtUtc = firstSeen ?? Now.AddDays(-60),
            SnapshotAtUtc = Now,
        };
    }
}
