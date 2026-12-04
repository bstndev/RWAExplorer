using RwaExplorer.Core.Analytics.Insights;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class NewTokensRuleTests
{
    private static readonly NewTokensRule Rule = new NewTokensRule(InsightOptions.Default);

    [Fact]
    public void Lists_tokens_first_seen_in_the_last_7_days_largest_value_first()
    {
        MarketState weekAgo = Previous(Token(1, symbol: "OLD"));
        MarketState now = Current(
            Token(1, symbol: "OLD"),
            Token(2, symbol: "SMALL", value: 100, firstSeen: Now.AddDays(-2)),
            Token(3, symbol: "BIG", value: 5_000, firstSeen: Now.AddDays(-6)),
            Token(4, symbol: "NOVAL", value: null, firstSeen: Now.AddHours(-1)),
            Token(5, symbol: "EIGHTDAYS", firstSeen: Now.AddDays(-8)));

        Insight? insight = Rule.Evaluate(now, weekAgo);

        Assert.NotNull(insight);
        Assert.Equal(InsightRuleIds.NewTokens, insight.RuleId);
        Assert.Equal("5 tokens tracked on Solana, 3 new in the last 7 days: BIG, SMALL, NOVAL.", insight.Headline);
        Assert.Equal(5, insight.Values["token_count"]);
        Assert.Equal(1, insight.Values["token_count_7d_ago"]);
        Assert.Equal(3, insight.Values["new_token_count"]);
        Assert.Equal("Mint3, Mint2, Mint4", insight.Labels["new_mints"]);
    }

    [Fact]
    public void Long_lists_are_cut()
    {
        MarketState weekAgo = Previous(Token(1));
        MarketState now = Current(
            Token(1, symbol: "A", value: 5, firstSeen: Now.AddDays(-1)),
            Token(2, symbol: "B", value: 4, firstSeen: Now.AddDays(-1)),
            Token(3, symbol: "C", value: 3, firstSeen: Now.AddDays(-1)),
            Token(4, symbol: "D", value: 2, firstSeen: Now.AddDays(-1)),
            Token(5, symbol: "E", value: 1, firstSeen: Now.AddDays(-1)));

        Insight? insight = Rule.Evaluate(now, weekAgo);

        Assert.NotNull(insight);
        Assert.EndsWith("5 new in the last 7 days: A, B, C and 2 more.", insight.Headline);
    }

    [Fact]
    public void No_new_token_is_not_notable()
    {
        MarketState weekAgo = Previous(Token(1));
        MarketState now = Current(Token(1), Token(2, firstSeen: Now.AddDays(-30)));

        Assert.Null(Rule.Evaluate(now, weekAgo));
    }

    [Fact]
    public void Silent_without_a_week_ago_state()
    {
        // A freshly filled database: every token looks new, which says nothing about the market.
        MarketState now = Current(Token(1, firstSeen: Now.AddDays(-1)), Token(2, firstSeen: Now.AddDays(-1)));

        Assert.Null(Rule.Evaluate(now, null));
    }
}
