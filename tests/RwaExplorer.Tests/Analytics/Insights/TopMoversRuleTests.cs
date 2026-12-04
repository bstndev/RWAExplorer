using RwaExplorer.Core.Analytics.Insights;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class TopMoversRuleTests
{
    private static readonly TopMoversRule Rule = new TopMoversRule(InsightOptions.Default);

    [Fact]
    public void Reports_the_largest_rise_and_fall_among_liquid_tokens()
    {
        MarketState now = Current(
            Token(1, symbol: "UP", liquidity: 60_000, change24h: 8.24),
            Token(2, symbol: "UP2", liquidity: 500_000, change24h: 3),
            Token(3, symbol: "DOWN", liquidity: 50_000, change24h: -5.1),
            // Huge moves on thin pools: ignored.
            Token(4, symbol: "THINUP", liquidity: 49_999, change24h: 90),
            Token(5, symbol: "NOLIQ", liquidity: null, change24h: -70));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal(InsightRuleIds.TopMovers, insight.RuleId);
        Assert.Equal("Top 24h movers among tokens with at least $50k of DEX liquidity: UP +8.2%, DOWN -5.1%.", insight.Headline);
        Assert.Equal(8.24, insight.Values["up_change_pct"]);
        Assert.Equal(-5.1, insight.Values["down_change_pct"]);
        Assert.Equal("Mint1", insight.Labels["up_mint"]);
        Assert.Equal("DOWN", insight.Labels["down_token"]);
    }

    [Fact]
    public void Reports_a_single_side_when_only_one_moved_enough()
    {
        MarketState now = Current(
            Token(1, symbol: "UP", liquidity: 60_000, change24h: 4),
            Token(2, symbol: "FLAT", liquidity: 60_000, change24h: -1.5));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal("Top 24h gainer among tokens with at least $50k of DEX liquidity: UP +4.0%.", insight.Headline);
        Assert.False(insight.Values.ContainsKey("down_change_pct"));
    }

    [Fact]
    public void Small_moves_are_not_notable()
    {
        MarketState now = Current(
            Token(1, liquidity: 60_000, change24h: 1.9),
            Token(2, liquidity: 60_000, change24h: -1.9));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void Tokens_without_a_usable_change_are_skipped()
    {
        MarketState now = Current(
            Token(1, liquidity: 60_000, change24h: null),
            Token(2, liquidity: 60_000, change24h: double.NaN),
            Token(3, liquidity: 60_000, change24h: double.NegativeInfinity));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void Equal_moves_pick_the_smallest_token_id()
    {
        MarketState now = Current(
            Token(7, symbol: "LATER", liquidity: 60_000, change24h: 5),
            Token(3, symbol: "FIRST", liquidity: 60_000, change24h: 5));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal("FIRST", insight.Labels["up_token"]);
    }
}
