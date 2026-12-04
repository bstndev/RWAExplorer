using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Tests.Analytics.Insights;

namespace RwaExplorer.Tests.Analytics;

public class DashboardMoversTests
{
    private static TokenStateRow Mover(int id, double? change, double? liquidity = 100_000, bool anomaly = false)
    {
        return InsightTestData.Token(id, liquidity: liquidity, cls: LiquidityClass.Tradable, change24h: change) with
        {
            PriceAnomaly = anomaly,
        };
    }

    [Fact]
    public void Gainers_and_losers_are_sorted_by_size_of_move()
    {
        TopMovers movers = DashboardFacts.Movers(new[]
        {
            Mover(1, 1.5), Mover(2, 4.0), Mover(3, -0.5), Mover(4, -6.2), Mover(5, 2.0),
        });

        Assert.Equal("2, 5, 1", DashboardTestIds.Of(movers.Gainers));
        Assert.Equal("4, 3", DashboardTestIds.Of(movers.Losers));
        Assert.Equal(5, movers.CandidateCount);
    }

    [Fact]
    public void Missing_or_non_finite_changes_are_left_out_not_read_as_zero()
    {
        TopMovers movers = DashboardFacts.Movers(new[]
        {
            Mover(1, null), Mover(2, double.NaN), Mover(3, double.PositiveInfinity), Mover(4, double.NegativeInfinity),
        });

        Assert.Empty(movers.Gainers);
        Assert.Empty(movers.Losers);
        Assert.Equal(0, movers.CandidateCount);
    }

    [Fact]
    public void Absurd_changes_are_left_out()
    {
        TopMovers movers = DashboardFacts.Movers(new[] { Mover(1, 900), Mover(2, -75), Mover(3, 50), Mover(4, -50) });

        Assert.Equal("3", DashboardTestIds.Of(movers.Gainers));
        Assert.Equal("4", DashboardTestIds.Of(movers.Losers));
    }

    [Fact]
    public void Tokens_with_little_or_unknown_liquidity_or_a_price_anomaly_are_left_out()
    {
        TopMovers movers = DashboardFacts.Movers(new[]
        {
            Mover(1, 10, liquidity: 49_999),
            Mover(2, 9, liquidity: null),
            Mover(3, 8, liquidity: double.NaN),
            Mover(4, 7, anomaly: true),
            Mover(5, 6, liquidity: 50_000),
        });

        Assert.Equal("5", DashboardTestIds.Of(movers.Gainers));
    }

    [Fact]
    public void A_flat_token_is_neither_a_gainer_nor_a_loser()
    {
        TopMovers movers = DashboardFacts.Movers(new[] { Mover(1, 0) });

        Assert.Empty(movers.Gainers);
        Assert.Empty(movers.Losers);
        Assert.Equal(1, movers.CandidateCount);
    }

    [Fact]
    public void Lists_are_capped_and_ties_are_broken_by_token_id()
    {
        TokenStateRow[] tokens = Enumerable.Range(1, 8).Select(i => Mover(9 - i, 3.0)).ToArray();

        TopMovers movers = DashboardFacts.Movers(tokens, DashboardOptions.Default with { ListSize = 3 });

        Assert.Equal("1, 2, 3", DashboardTestIds.Of(movers.Gainers));
    }
}

public class DashboardHighValueLowLiquidityTests
{
    [Fact]
    public void Lists_verified_high_value_tokens_that_are_thin_or_illiquid_largest_first()
    {
        HighValueLowLiquidityList list = DashboardFacts.HighValueLowLiquidity(new[]
        {
            InsightTestData.Token(1, value: 2_000_000, cls: LiquidityClass.Thin),
            InsightTestData.Token(2, value: 5_000_000, cls: LiquidityClass.Illiquid),
            InsightTestData.Token(3, value: 9_000_000, cls: LiquidityClass.Tradable),
            InsightTestData.Token(4, value: 8_000_000, cls: LiquidityClass.NoData, liquidity: null),
            InsightTestData.Token(5, value: 999_999, cls: LiquidityClass.Illiquid),
            InsightTestData.Token(6, value: 1_000_000, cls: LiquidityClass.Illiquid, status: ValueStatus.Capped),
        });

        Assert.Equal("2, 1, 6", DashboardTestIds.Of(list.Top));
        Assert.Equal(3, list.MatchCount);
        Assert.Equal(8_000_000, list.CombinedValueUsd);
    }

    [Fact]
    public void Unverified_or_unusable_values_never_count()
    {
        HighValueLowLiquidityList list = DashboardFacts.HighValueLowLiquidity(new[]
        {
            InsightTestData.Token(1, value: 50_000_000, cls: LiquidityClass.Illiquid, status: ValueStatus.Unverified),
            InsightTestData.Token(2, value: 50_000_000, cls: LiquidityClass.Illiquid, status: ValueStatus.NoData),
            InsightTestData.Token(3, value: double.NaN, cls: LiquidityClass.Illiquid),
            InsightTestData.Token(4, value: null, cls: LiquidityClass.Thin),
        });

        Assert.Empty(list.Top);
        Assert.Equal(0, list.MatchCount);
        Assert.Equal(0, list.CombinedValueUsd);
    }

    [Fact]
    public void Only_the_first_rows_are_listed_but_all_matches_are_counted()
    {
        TokenStateRow[] tokens = Enumerable.Range(1, 7)
            .Select(i => InsightTestData.Token(i, value: 1_000_000 * i, cls: LiquidityClass.Illiquid))
            .ToArray();

        HighValueLowLiquidityList list = DashboardFacts.HighValueLowLiquidity(tokens);

        Assert.Equal("7, 6, 5, 4, 3", DashboardTestIds.Of(list.Top));
        Assert.Equal(7, list.MatchCount);
        Assert.Equal(28_000_000, list.CombinedValueUsd);
    }
}

internal static class DashboardTestIds
{
    /// <summary>Token ids of a list, in order: "2, 5, 1".</summary>
    public static string Of(IEnumerable<TokenStateRow> tokens)
    {
        return string.Join(", ", tokens.Select(t => t.TokenId));
    }
}
