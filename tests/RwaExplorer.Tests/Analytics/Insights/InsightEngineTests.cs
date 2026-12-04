using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Core.Domain;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class InsightEngineTests
{
    private sealed class FixedRule : IInsightRule
    {
        private readonly bool _notable;

        public FixedRule(string id, bool notable)
        {
            Id = id;
            _notable = notable;
        }

        public string Id { get; }

        public Insight? Evaluate(MarketState now, MarketState? weekAgo)
        {
            if (!_notable)
            {
                return null;
            }

            return new Insight(Id, Id, new Dictionary<string, double>(), new Dictionary<string, string>());
        }
    }

    [Fact]
    public void Keeps_rule_order_and_drops_rules_with_nothing_to_say()
    {
        var engine = new InsightEngine(new IInsightRule[]
        {
            new FixedRule("c", true),
            new FixedRule("a", false),
            new FixedRule("b", true),
        });

        IReadOnlyList<Insight> insights = engine.Run(Current(), null);

        Assert.Equal("c,b", string.Join(",", insights.Select(i => i.RuleId)));
    }

    [Fact]
    public void Default_engine_runs_the_report_rules_in_a_fixed_order()
    {
        InsightEngine engine = InsightEngine.CreateDefault(InsightOptions.Default);

        Assert.Equal(
            new[]
            {
                InsightRuleIds.MarketTotals,
                InsightRuleIds.NewTokens,
                InsightRuleIds.TopMovers,
                InsightRuleIds.HighValueIlliquid,
                InsightRuleIds.VersionPriceGap,
            },
            engine.Rules.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Without_a_week_ago_state_only_the_rules_that_do_not_need_it_speak()
    {
        InsightEngine engine = InsightEngine.CreateDefault(InsightOptions.Default);
        MarketState now = Current(
            Token(1, rwa: "nvidia", symbol: "NVDAx", value: 5_000_000, liquidity: 200_000, cls: LiquidityClass.Tradable,
                change24h: 6, onchainPrice: 180, firstSeen: Now.AddDays(-1)),
            Token(2, rwa: "nvidia", symbol: "NVDAon", value: 2_000_000, liquidity: 100, cls: LiquidityClass.Illiquid,
                change24h: -9),
            Token(3, rwa: "nvidia", symbol: "NVDAb", value: 1_000, liquidity: 100_000, cls: LiquidityClass.Tradable,
                onchainPrice: 190));

        IReadOnlyList<Insight> insights = engine.Run(now, null);

        Assert.Equal(
            InsightRuleIds.TopMovers + "," + InsightRuleIds.HighValueIlliquid + "," + InsightRuleIds.VersionPriceGap,
            string.Join(",", insights.Select(i => i.RuleId)));
    }

    [Fact]
    public void An_empty_market_gives_no_insight()
    {
        InsightEngine engine = InsightEngine.CreateDefault(InsightOptions.Default);

        Assert.Empty(engine.Run(Current(), Previous()));
    }
}
