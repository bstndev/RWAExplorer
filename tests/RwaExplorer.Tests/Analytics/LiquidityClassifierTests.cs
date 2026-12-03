using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

public class LiquidityClassifierTests
{
    // Real Solana tokens from the data POC (2026-12-03): liquidity, 24h volume, Solana value (capped).
    [Theory]
    [InlineData("XAUt0 (Tether)", 974_797, 1_474_534, 8_680_000, LiquidityClass.Tradable, LiquidityReason.Tradable)]
    [InlineData("PAXG (Paxos): deep pool but small vs value", 156_249, 919_916, 18_450_000, LiquidityClass.Thin, LiquidityReason.LowRatio)]
    [InlineData("tqqqx: $48k pool but $988 traded", 47_764, 988, 10_000_000, LiquidityClass.Illiquid, LiquidityReason.LowVolume)]
    [InlineData("slvon (Ondo): $37k pool, $171 traded", 36_769, 171, 2_000_000, LiquidityClass.Illiquid, LiquidityReason.LowVolume)]
    [InlineData("strcon (Ondo): empty pool", 0, 0, 3_530_000, LiquidityClass.Illiquid, LiquidityReason.LowVolume)]
    [InlineData("sndkx: $3.4k pool (volume assumed)", 3_409, 25_000, 23_000_000, LiquidityClass.Illiquid, LiquidityReason.LowLiquidity)]
    [InlineData("MKS PAMP gold", 705_720, 23_200, 3_050_000, LiquidityClass.Tradable, LiquidityReason.Tradable)]
    public void Classifies_real_poc_cases(string token, double liquidity, double volume, double value, LiquidityClass expected, LiquidityReason reason)
    {
        LiquidityAssessment result = LiquidityClassifier.Classify(liquidity, volume, value);

        Assert.True(expected == result.Class, $"{token}: expected {expected}, got {result.Class} ({result.Reason})");
        Assert.Equal(reason, result.Reason);
    }

    [Fact]
    public void No_pool_is_no_data()
    {
        LiquidityAssessment result = LiquidityClassifier.Classify(null, null, 7_130_000);

        Assert.Equal(LiquidityClass.NoData, result.Class);
        Assert.Equal(LiquidityReason.NoPool, result.Reason);
        Assert.Null(result.Ratio);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void Invalid_liquidity_is_no_data(double liquidity)
    {
        Assert.Equal(LiquidityClass.NoData, LiquidityClassifier.Classify(liquidity, 10_000, 1_000_000).Class);
    }

    [Fact]
    public void Missing_volume_counts_as_zero()
    {
        LiquidityAssessment result = LiquidityClassifier.Classify(500_000, null, 1_000_000);

        Assert.Equal(LiquidityClass.Illiquid, result.Class);
        Assert.Equal(LiquidityReason.LowVolume, result.Reason);
    }

    [Fact]
    public void Thresholds_are_inclusive()
    {
        // Exactly $50k liquidity, exactly 2 % of value, exactly $1k volume → Tradable.
        LiquidityAssessment result = LiquidityClassifier.Classify(50_000, 1_000, 2_500_000);

        Assert.Equal(LiquidityClass.Tradable, result.Class);
        Assert.Equal(0.02, result.Ratio!.Value, 10);
    }

    [Fact]
    public void Just_below_thresholds_falls_to_lower_class()
    {
        Assert.Equal(LiquidityClass.Illiquid, LiquidityClassifier.Classify(50_000, 999.99, 2_500_000).Class);
        Assert.Equal(LiquidityClass.Thin, LiquidityClassifier.Classify(49_999.99, 1_000, 100_000).Class);
        Assert.Equal(LiquidityClass.Illiquid, LiquidityClassifier.Classify(4_999.99, 1_000, 100_000).Class);
        Assert.Equal(LiquidityClass.Thin, LiquidityClassifier.Classify(5_000, 1_000, 100_000).Class);
    }

    [Fact]
    public void Unknown_value_is_judged_on_absolute_liquidity_only()
    {
        LiquidityAssessment result = LiquidityClassifier.Classify(200_000, 50_000, null);

        Assert.Equal(LiquidityClass.Tradable, result.Class);
        Assert.Equal(LiquidityReason.TradableRatioUnknown, result.Reason);
        Assert.Null(result.Ratio);
    }

    [Fact]
    public void Zero_value_gives_no_ratio()
    {
        Assert.Null(LiquidityClassifier.Classify(200_000, 50_000, 0).Ratio);
    }

    [Fact]
    public void Ratio_is_reported_even_when_illiquid()
    {
        LiquidityAssessment result = LiquidityClassifier.Classify(1_000, 0, 100_000);

        Assert.Equal(0.01, result.Ratio!.Value, 10);
    }

    [Fact]
    public void Custom_thresholds_are_honoured()
    {
        var strict = new LiquidityThresholds { TradableMinLiquidityUsd = 1_000_000 };

        Assert.Equal(LiquidityClass.Tradable, LiquidityClassifier.Classify(974_797, 1_474_534, 8_680_000).Class);
        Assert.Equal(LiquidityClass.Thin, LiquidityClassifier.Classify(974_797, 1_474_534, 8_680_000, strict).Class);
    }
}
