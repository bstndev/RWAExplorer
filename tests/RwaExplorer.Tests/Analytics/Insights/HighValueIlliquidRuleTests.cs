using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Core.Domain;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class HighValueIlliquidRuleTests
{
    private static readonly HighValueIlliquidRule Rule = new HighValueIlliquidRule(InsightOptions.Default);

    [Fact]
    public void Counts_verified_high_value_tokens_classed_illiquid()
    {
        MarketState now = Current(
            Token(1, symbol: "BIG", value: 5_000_000, liquidity: 1_200, cls: LiquidityClass.Illiquid),
            Token(2, symbol: "MID", value: 2_000_000, liquidity: 800, cls: LiquidityClass.Illiquid),
            // Too small, tradable, or value not verified: not counted.
            Token(3, value: 900_000, liquidity: 10, cls: LiquidityClass.Illiquid),
            Token(4, value: 9_000_000, liquidity: 900_000, cls: LiquidityClass.Tradable),
            Token(5, value: 50_000_000, status: ValueStatus.Unverified, liquidity: 10, cls: LiquidityClass.Illiquid));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal(InsightRuleIds.HighValueIlliquid, insight.RuleId);
        Assert.Equal(
            "2 tokens worth over $1M each are illiquid on Solana DEXs ($7M combined), led by BIG ($5M of value, $1.2k of liquidity).",
            insight.Headline);
        Assert.Equal(2, insight.Values["count"]);
        Assert.Equal(7_000_000, insight.Values["combined_value_usd"]);
        Assert.Equal("Mint1", insight.Labels["top_mint"]);
    }

    [Fact]
    public void A_single_token_reads_naturally_and_unknown_liquidity_is_said_so()
    {
        MarketState now = Current(
            Token(1, symbol: "LONE", value: 3_000_000, liquidity: null, cls: LiquidityClass.Illiquid));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal(
            "1 token worth over $1M is illiquid on Solana DEXs: LONE ($3M of value, no known DEX liquidity).",
            insight.Headline);
        Assert.False(insight.Values.ContainsKey("top_liquidity_usd"));
    }

    [Fact]
    public void Nothing_to_say_when_no_token_matches()
    {
        MarketState now = Current(
            Token(1, value: 5_000_000, liquidity: 900_000, cls: LiquidityClass.Tradable),
            Token(2, value: 10, liquidity: 1, cls: LiquidityClass.Illiquid));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void Missing_values_are_never_counted()
    {
        MarketState now = Current(
            Token(1, value: null, status: ValueStatus.NoData, cls: LiquidityClass.Illiquid),
            Token(2, value: double.PositiveInfinity, cls: LiquidityClass.Illiquid));

        Assert.Null(Rule.Evaluate(now, null));
    }
}
