using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

public class ValuationServiceTests
{
    [Fact]
    public void Paxg_uses_coin_price_and_solana_supply_not_the_global_market_cap()
    {
        // Real data (POC 2026-12-03): onchain market_cap_usd said $1.67B, the Solana value is ~$18.4M.
        ValuationResult result = ValuationService.Value(new ValuationInput(
            SolanaSupply: 4_924.640696,
            OnchainPriceUsd: 3_739.89,
            LiquidityUsd: 156_249,
            CoinPriceUsd: 3_746.38,
            CoinMarketCapUsd: 1_677_132_969,
            RwaPriceUsd: 3_740.43));

        Assert.Equal(ReferencePriceSource.Coin, result.ReferencePriceSource);
        Assert.Equal(ValueStatus.Ok, result.Status);
        Assert.Equal(4_924.640696 * 3_746.38, result.SolanaValueUsd!.Value, 3);
        Assert.InRange(result.SolanaValueUsd.Value, 18_000_000, 19_000_000);
        Assert.False(result.PriceAnomaly);
        Assert.InRange(result.PriceDeviation!.Value, 0, 0.01);
        Assert.Equal(result.SolanaValueUsd, result.TrustedValueUsd);
    }

    [Fact]
    public void Nbisx_dust_pool_price_is_flagged_and_not_used()
    {
        // Real data: $0.79 of liquidity gave an onchain price of $839,422 for a $106 share → $116B "value".
        ValuationResult result = ValuationService.Value(new ValuationInput(
            SolanaSupply: 138_576,
            OnchainPriceUsd: 839_422.81,
            LiquidityUsd: 0.79,
            CoinPriceUsd: null,
            CoinMarketCapUsd: null,
            RwaPriceUsd: 106.53));

        Assert.Equal(ReferencePriceSource.Rwa, result.ReferencePriceSource);
        Assert.True(result.PriceAnomaly);
        Assert.True(result.PriceDeviation > 7_000);
        Assert.InRange(result.SolanaValueUsd!.Value, 14_000_000, 15_000_000); // not $116B
        Assert.Equal(ValueStatus.Unverified, result.Status);                  // no global market cap to check
        Assert.Null(result.TrustedValueUsd);                                   // excluded from totals
    }

    [Fact]
    public void Antx_value_above_global_market_cap_is_capped()
    {
        // POC: supply × price gave $1.79B on Solana for a $26.7M global market cap (×67).
        ValuationResult result = ValuationService.Value(new ValuationInput(
            SolanaSupply: 14_900_000,
            OnchainPriceUsd: 120,
            LiquidityUsd: 50_000,
            CoinPriceUsd: 120.17,
            CoinMarketCapUsd: 26_690_000,
            RwaPriceUsd: null));

        Assert.Equal(ValueStatus.Capped, result.Status);
        Assert.Equal(26_690_000, result.SolanaValueUsd);
        Assert.True(result.RawValueUsd > 1_700_000_000);
        Assert.Equal(26_690_000, result.TrustedValueUsd);
    }

    [Fact]
    public void Nvdax_part_of_supply_on_other_chains_is_kept_as_is()
    {
        // POC: Solana value $78.5M for a $134.6M global market cap (rest on other chains).
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: 528_918, OnchainPriceUsd: 148.4, LiquidityUsd: 4_258_447,
            CoinPriceUsd: 148.49, CoinMarketCapUsd: 134_555_580, RwaPriceUsd: 148.15));

        Assert.Equal(ValueStatus.Ok, result.Status);
        Assert.InRange(result.SolanaValueUsd!.Value, 78_000_000, 79_000_000);
    }

    [Theory]
    [InlineData(1.04, ValueStatus.Ok)]     // within the 5 % tolerance
    [InlineData(1.05, ValueStatus.Ok)]     // boundary: not capped
    [InlineData(1.06, ValueStatus.Capped)]
    public void Cap_tolerance(double rawOverCap, ValueStatus expected)
    {
        const double cap = 1_000_000;
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: rawOverCap * cap / 100, OnchainPriceUsd: 100, LiquidityUsd: 10_000,
            CoinPriceUsd: 100, CoinMarketCapUsd: cap, RwaPriceUsd: null));

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public void Reference_price_order_is_coin_then_rwa_then_onchain()
    {
        ValuationResult all = ValuationService.Value(new ValuationInput(1, 10, 100_000, CoinPriceUsd: 11, CoinMarketCapUsd: 1e9, RwaPriceUsd: 12));
        ValuationResult noCoin = ValuationService.Value(new ValuationInput(1, 10, 100_000, CoinPriceUsd: null, CoinMarketCapUsd: null, RwaPriceUsd: 12));
        ValuationResult onchainOnly = ValuationService.Value(new ValuationInput(1, 10, 100_000, CoinPriceUsd: null, CoinMarketCapUsd: null, RwaPriceUsd: null));

        Assert.Equal((11.0, ReferencePriceSource.Coin), (all.ReferencePriceUsd!.Value, all.ReferencePriceSource));
        Assert.Equal((12.0, ReferencePriceSource.Rwa), (noCoin.ReferencePriceUsd!.Value, noCoin.ReferencePriceSource));
        Assert.Equal((10.0, ReferencePriceSource.Onchain), (onchainOnly.ReferencePriceUsd!.Value, onchainOnly.ReferencePriceSource));
    }

    [Fact]
    public void Onchain_price_is_not_trusted_below_the_liquidity_floor()
    {
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: 1_000, OnchainPriceUsd: 10, LiquidityUsd: 4_999,
            CoinPriceUsd: null, CoinMarketCapUsd: null, RwaPriceUsd: null));

        Assert.Equal(ReferencePriceSource.None, result.ReferencePriceSource);
        Assert.Equal(ValueStatus.NoData, result.Status);
        Assert.Null(result.SolanaValueUsd);
    }

    [Fact]
    public void Onchain_reference_is_never_compared_with_itself()
    {
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: 1_000, OnchainPriceUsd: 10, LiquidityUsd: 10_000,
            CoinPriceUsd: null, CoinMarketCapUsd: null, RwaPriceUsd: null));

        Assert.Equal(ReferencePriceSource.Onchain, result.ReferencePriceSource);
        Assert.Null(result.PriceDeviation);
        Assert.False(result.PriceAnomaly);
        Assert.Equal(ValueStatus.Unverified, result.Status);
    }

    [Theory]
    [InlineData(0.20, false)]  // exactly at the threshold: not an anomaly
    [InlineData(0.21, true)]
    [InlineData(-0.25, true)]  // below the reference counts too
    public void Anomaly_threshold(double relativeGap, bool expected)
    {
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: 1, OnchainPriceUsd: 100 * (1 + relativeGap), LiquidityUsd: 0,
            CoinPriceUsd: 100, CoinMarketCapUsd: 1e9, RwaPriceUsd: null));

        Assert.Equal(expected, result.PriceAnomaly);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Invalid_supply_gives_no_value_but_keeps_the_reference_price(double? supply)
    {
        ValuationResult result = ValuationService.Value(new ValuationInput(supply, OnchainPriceUsd: 100, LiquidityUsd: 0,
            CoinPriceUsd: 100, CoinMarketCapUsd: 1e9, RwaPriceUsd: null));

        Assert.Equal(ValueStatus.NoData, result.Status);
        Assert.Null(result.SolanaValueUsd);
        Assert.Equal(100, result.ReferencePriceUsd);
    }

    [Fact]
    public void Missing_onchain_price_means_no_deviation()
    {
        ValuationResult result = ValuationService.Value(new ValuationInput(SolanaSupply: 10, OnchainPriceUsd: null, LiquidityUsd: null,
            CoinPriceUsd: 100, CoinMarketCapUsd: 1e9, RwaPriceUsd: null));

        Assert.Null(result.PriceDeviation);
        Assert.False(result.PriceAnomaly);
        Assert.Equal(ValueStatus.Ok, result.Status);
    }

    [Fact]
    public void Unverified_values_feed_the_liquidity_classifier_as_unknown()
    {
        // Unverified value → TrustedValueUsd null → classifier judges on absolute liquidity only.
        ValuationResult valuation = ValuationService.Value(new ValuationInput(SolanaSupply: 1_000_000, OnchainPriceUsd: 100, LiquidityUsd: 300_000,
            CoinPriceUsd: 100, CoinMarketCapUsd: null, RwaPriceUsd: null));
        LiquidityAssessment liquidity = LiquidityClassifier.Classify(300_000, 50_000, valuation.TrustedValueUsd);

        Assert.Equal(ValueStatus.Unverified, valuation.Status);
        Assert.Equal(LiquidityClass.Tradable, liquidity.Class);
        Assert.Equal(LiquidityReason.TradableRatioUnknown, liquidity.Reason);
    }

    [Theory]
    [InlineData(ValueStatus.Ok, true)]
    [InlineData(ValueStatus.Capped, true)]
    [InlineData(ValueStatus.Unverified, false)]
    [InlineData(ValueStatus.NoData, false)]
    public void Only_verified_values_count_in_totals(ValueStatus status, bool expected)
    {
        Assert.Equal(expected, status.CountsInTotals());
    }
}
