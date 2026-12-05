using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Tests.Analytics;

namespace RwaExplorer.Tests.Analytics;

public class DashboardMoversTests
{
    private static TokenStateRow Mover(int id, double? change, double? liquidity = 100_000, bool anomaly = false)
    {
        return TokenTestData.Token(id, liquidity: liquidity, cls: LiquidityClass.Tradable, change24h: change) with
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

public class DashboardMostLiquidTests
{
    [Fact]
    public void Lists_tokens_by_liquidity_largest_first_and_skips_unknown()
    {
        TokenRanking list = DashboardFacts.MostLiquid(new[]
        {
            TokenTestData.Token(1, liquidity: 2_000_000),
            TokenTestData.Token(2, liquidity: 5_000_000),
            TokenTestData.Token(3, liquidity: null),
            TokenTestData.Token(4, liquidity: 0),
        });

        Assert.Equal("2, 1", DashboardTestIds.Of(list.Top));
        Assert.Equal(2, list.CandidateCount);
    }

    [Fact]
    public void Only_the_first_rows_are_listed_but_all_candidates_are_counted()
    {
        TokenStateRow[] tokens = Enumerable.Range(1, 8)
            .Select(i => TokenTestData.Token(i, liquidity: 100_000 * i))
            .ToArray();

        TokenRanking list = DashboardFacts.MostLiquid(tokens);

        Assert.Equal("8, 7, 6, 5, 4, 3", DashboardTestIds.Of(list.Top));
        Assert.Equal(8, list.CandidateCount);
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
