using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Core.Domain;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class MarketTotalsRuleTests
{
    private static readonly MarketTotalsRule Rule = new MarketTotalsRule(InsightOptions.Default);

    [Fact]
    public void Reports_totals_with_their_7_day_change_when_value_moved_enough()
    {
        MarketState weekAgo = Previous(Token(1, value: 1_000_000, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_100_000, liquidity: 99_000));

        Insight? insight = Rule.Evaluate(now, weekAgo);

        Assert.NotNull(insight);
        Assert.Equal(InsightRuleIds.MarketTotals, insight.RuleId);
        Assert.Equal(
            "Verified tokenized value on Solana: $1.1M (+10.0% over 7 days). DEX liquidity: $99k (-1.0% over 7 days).",
            insight.Headline);
        Assert.Equal(10, insight.Values["value_change_pct"], 6);
        Assert.Equal(1_000_000, insight.Values["value_usd_7d_ago"]);
        Assert.Equal(-1, insight.Values["liquidity_change_pct"], 6);
        Assert.Equal("2026-11-27T00:00:00.0000000Z", insight.Labels["compared_to_utc"]);
    }

    [Fact]
    public void A_liquidity_move_alone_is_notable()
    {
        MarketState weekAgo = Previous(Token(1, value: 1_000_000, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_000_000, liquidity: 80_000));

        Insight? insight = Rule.Evaluate(now, weekAgo);

        Assert.NotNull(insight);
        Assert.Contains("DEX liquidity: $80k (-20.0% over 7 days)", insight.Headline);
    }

    [Fact]
    public void Small_changes_are_not_notable()
    {
        MarketState weekAgo = Previous(Token(1, value: 1_000_000, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_020_000, liquidity: 101_000));

        Assert.Null(Rule.Evaluate(now, weekAgo));
    }

    [Fact]
    public void A_zero_threshold_always_prints_the_totals()
    {
        var rule = new MarketTotalsRule(InsightOptions.Default with { TotalsMinChangePct = 0 });
        MarketState weekAgo = Previous(Token(1, value: 1_000_000, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_000_000, liquidity: 100_000));

        Assert.NotNull(rule.Evaluate(now, weekAgo));
    }

    [Fact]
    public void Silent_without_a_week_ago_state()
    {
        MarketState now = Current(Token(1, value: 1_000_000, liquidity: 100_000));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void No_verified_value_a_week_ago_means_an_unknown_change_not_a_jump()
    {
        // A week ago nothing was verified (total 0): the value change is unknown, and liquidity barely moved.
        MarketState weekAgo = Previous(Token(1, value: 1_000_000, status: ValueStatus.Unverified, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_000_000, liquidity: 100_000));

        Assert.Null(Rule.Evaluate(now, weekAgo));
    }

    [Fact]
    public void An_unknown_value_change_is_left_out_of_the_sentence()
    {
        MarketState weekAgo = Previous(Token(1, value: null, status: ValueStatus.NoData, liquidity: 100_000));
        MarketState now = Current(Token(1, value: 1_000_000, liquidity: 150_000));

        Insight? insight = Rule.Evaluate(now, weekAgo);

        Assert.NotNull(insight);
        Assert.Equal("Verified tokenized value on Solana: $1M. DEX liquidity: $150k (+50.0% over 7 days).", insight.Headline);
        Assert.False(insight.Values.ContainsKey("value_change_pct"));
        Assert.False(insight.Values.ContainsKey("value_usd_7d_ago"));
    }
}
