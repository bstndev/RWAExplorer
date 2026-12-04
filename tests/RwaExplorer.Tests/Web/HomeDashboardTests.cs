using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Tests.Analytics.Insights;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Pulse;

namespace RwaExplorer.Tests.Web;

internal static class HomeModelTestData
{
    /// <summary>A dashboard model built the way the controller builds it.</summary>
    public static HomeIndexModel Model(IReadOnlyList<TokenStateRow> tokens, PulseDay? pulse = null)
    {
        MarketSummary summary = MarketAggregator.Summarize(tokens.Select(t => t.ToMarketRow()));
        return new HomeIndexModel(
            summary,
            DashboardFacts.Movers(tokens),
            DashboardFacts.HighValueLowLiquidity(tokens),
            DashboardOptions.Default,
            pulse,
            pulse,
            MatrixInsights.Build(MatrixBuilder.Facts(tokens)));
    }

    /// <summary>A dashboard model with the given totals and empty lists.</summary>
    public static HomeIndexModel Model(MarketSummary summary)
    {
        return new HomeIndexModel(
            summary,
            DashboardFacts.Movers(Array.Empty<TokenStateRow>()),
            DashboardFacts.HighValueLowLiquidity(Array.Empty<TokenStateRow>()),
            DashboardOptions.Default,
            null,
            null,
            Array.Empty<MatrixInsight>());
    }
}

public class HomeDashboardTests
{
    private static TokenStateRow Version(int id, string rwa, string issuer)
    {
        return InsightTestData.Token(id, rwa: rwa) with { IssuerId = issuer };
    }

    [Fact]
    public void Multi_issuer_sentence_is_computed_from_the_data()
    {
        HomeIndexModel model = HomeModelTestData.Model(new[]
        {
            Version(1, "nvidia", "xstocks"), Version(2, "nvidia", "ondo"),
            Version(3, "tesla", "xstocks"), Version(4, "tesla", "ondo"),
            Version(5, "gold", "paxos"),
        });

        Assert.Equal("2 RWAs exist in 2+ versions on Solana, from different issuers.", model.MultiIssuerSentence);
    }

    [Fact]
    public void Multi_issuer_sentence_handles_one_and_none()
    {
        HomeIndexModel one = HomeModelTestData.Model(new[] { Version(1, "nvidia", "xstocks"), Version(2, "nvidia", "ondo") });
        HomeIndexModel none = HomeModelTestData.Model(new[] { Version(1, "nvidia", "xstocks") });

        Assert.StartsWith("1 RWA exists", one.MultiIssuerSentence, StringComparison.Ordinal);
        Assert.StartsWith("No RWA exists", none.MultiIssuerSentence, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_tile_links_to_its_list()
    {
        HomeIndexModel model = HomeModelTestData.Model(new[] { Version(1, "nvidia", "xstocks") });

        Assert.Equal(5, model.Tiles.Count);
        Assert.Equal("/tokens", model.Tiles.Single(t => t.Label == "Tokenized value").Href);
        Assert.Equal("/rwas", model.Tiles.Single(t => t.Label == "RWAs").Href);
        Assert.Equal("/issuers", model.Tiles.Single(t => t.Label == "Issuers").Href);
        Assert.Equal("/tokens", model.Tiles.Single(t => t.Label == "Tokens").Href);
    }

    [Fact]
    public void Captions_quote_the_thresholds_in_use()
    {
        HomeIndexModel model = HomeModelTestData.Model(Array.Empty<TokenStateRow>());

        Assert.Contains("$1M", model.LowLiquidityRule, StringComparison.Ordinal);
        Assert.Contains("$50k", model.LowLiquidityRule, StringComparison.Ordinal);
        Assert.Contains("2.0%", model.LowLiquidityRule, StringComparison.Ordinal);
        Assert.Contains("$50k", model.MoversRule, StringComparison.Ordinal);
        Assert.Contains("±50%", model.MoversRule, StringComparison.Ordinal);
        Assert.False(model.HasMovers);
    }

    [Fact]
    public void Liquidity_ratio_is_unknown_without_a_verified_value()
    {
        TokenStateRow verified = InsightTestData.Token(1, value: 2_000_000, liquidity: 20_000);
        TokenStateRow unverified = InsightTestData.Token(2, value: 2_000_000, liquidity: 20_000, status: ValueStatus.Unverified);

        Assert.Equal(0.01, HomeIndexModel.LiquidityRatio(verified));
        Assert.Null(HomeIndexModel.LiquidityRatio(unverified));
    }

    [Fact]
    public void Token_links_use_the_mint()
    {
        Assert.Equal("/token/Mint7", HomeIndexModel.TokenHref(InsightTestData.Token(7)));
    }
}
