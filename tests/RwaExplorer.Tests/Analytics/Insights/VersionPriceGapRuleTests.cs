using RwaExplorer.Core.Analytics.Insights;
using static RwaExplorer.Tests.Analytics.Insights.InsightTestData;

namespace RwaExplorer.Tests.Analytics.Insights;

public class VersionPriceGapRuleTests
{
    private static readonly VersionPriceGapRule Rule = new VersionPriceGapRule(InsightOptions.Default);

    [Fact]
    public void Reports_the_largest_gap_between_liquid_versions_of_one_rwa()
    {
        MarketState now = Current(
            Token(1, rwa: "nvidia", symbol: "NVDAx", liquidity: 200_000, onchainPrice: 180),
            Token(2, rwa: "nvidia", symbol: "NVDAon", liquidity: 60_000, onchainPrice: 183.6),
            // Thin pool with an absurd price: ignored.
            Token(3, rwa: "nvidia", symbol: "NVDAthin", liquidity: 1_000, onchainPrice: 150),
            // A smaller gap on another RWA.
            Token(4, rwa: "tesla", symbol: "TSLAx", liquidity: 200_000, onchainPrice: 400),
            Token(5, rwa: "tesla", symbol: "TSLAon", liquidity: 200_000, onchainPrice: 405));

        Insight? insight = Rule.Evaluate(now, null);

        Assert.NotNull(insight);
        Assert.Equal(InsightRuleIds.VersionPriceGap, insight.RuleId);
        Assert.Equal(
            "Largest price gap between two versions of NVIDIA on Solana: NVDAx at $180.00 vs NVDAon at $183.60 (2.0%).",
            insight.Headline);
        Assert.Equal(2, insight.Values["gap_pct"], 6);
        Assert.Equal("nvidia", insight.Labels["rwa_id"]);
        Assert.Equal("Mint1", insight.Labels["low_mint"]);
        Assert.Equal("Mint2", insight.Labels["high_mint"]);
    }

    [Fact]
    public void Small_gaps_are_not_notable()
    {
        MarketState now = Current(
            Token(1, rwa: "nvidia", liquidity: 200_000, onchainPrice: 180),
            Token(2, rwa: "nvidia", liquidity: 200_000, onchainPrice: 181));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void Implausible_gaps_are_ignored()
    {
        // A 10x gap means the tokens do not stand for the same quantity of the asset.
        MarketState now = Current(
            Token(1, rwa: "nvidia", liquidity: 200_000, onchainPrice: 18),
            Token(2, rwa: "nvidia", liquidity: 200_000, onchainPrice: 180));

        Assert.Null(Rule.Evaluate(now, null));
    }

    [Fact]
    public void Needs_two_liquid_versions_with_a_price()
    {
        MarketState now = Current(
            Token(1, rwa: "nvidia", liquidity: 200_000, onchainPrice: 180),
            Token(2, rwa: "nvidia", liquidity: 200_000, onchainPrice: null),
            Token(3, rwa: "nvidia", liquidity: null, onchainPrice: 190),
            Token(4, rwa: "nvidia", liquidity: 200_000, onchainPrice: -5),
            Token(5, rwa: "tesla", liquidity: 200_000, onchainPrice: 400));

        Assert.Null(Rule.Evaluate(now, null));
    }
}
