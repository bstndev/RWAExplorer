using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

public class MarketAggregatorTests
{
    private static int _nextId = 1;

    private static TokenMarketRow Row(
        string rwa, string? issuer, string? assetType, double? value, ValueStatus status, double? liquidity, LiquidityClass cls)
    {
        return new TokenMarketRow(_nextId++, rwa, assetType, issuer, value, status, liquidity, cls);
    }

    private static MarketAggregate Find(IReadOnlyList<MarketAggregate> list, string key)
    {
        return list.Single(a => a.Key == key);
    }

    [Fact]
    public void Empty_market_gives_zero_totals_and_no_ratio()
    {
        MarketSummary summary = MarketAggregator.Summarize(Array.Empty<TokenMarketRow>());

        Assert.Equal(0, summary.Totals.TokenCount);
        Assert.Equal(0, summary.Totals.ValueUsd);
        Assert.Null(summary.Totals.LiquidityRatio);
        Assert.Empty(summary.ByAssetType);
        Assert.Empty(summary.ByIssuer);
        Assert.Empty(summary.ByRwa);
        Assert.Equal(0, summary.MultiIssuerRwaCount);
    }

    [Fact]
    public void Only_verified_values_enter_totals()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("nvidia", "xstocks", "stock", 1_000, ValueStatus.Ok, 100, LiquidityClass.Tradable),
            Row("nvidia", "ondo", "stock", 500, ValueStatus.Capped, 50, LiquidityClass.Thin),
            Row("nvidia", "backpack", "stock", 9_999_999, ValueStatus.Unverified, 400, LiquidityClass.Thin),
            Row("tesla", "xstocks", "stock", null, ValueStatus.NoData, null, LiquidityClass.NoData),
        };

        MarketAggregate totals = MarketAggregator.Summarize(rows).Totals;

        Assert.Equal(4, totals.TokenCount);
        Assert.Equal(1_500, totals.ValueUsd);
        Assert.Equal(2, totals.TokensWithoutTrustedValue);
    }

    [Fact]
    public void Ratio_uses_only_the_liquidity_of_tokens_with_a_verified_value()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("gold", "paxos", "commodity", 1_000, ValueStatus.Ok, 50, LiquidityClass.Thin),
            // Unverified: its $400 of liquidity is in the liquidity total but must not inflate the ratio.
            Row("gold", "tether", "commodity", 7_000, ValueStatus.Unverified, 400, LiquidityClass.Thin),
        };

        MarketAggregate totals = MarketAggregator.Summarize(rows).Totals;

        Assert.Equal(450, totals.LiquidityUsd);
        Assert.Equal(50, totals.VerifiedLiquidityUsd);
        Assert.Equal(0.05, totals.LiquidityRatio!.Value, 6);
    }

    [Fact]
    public void Ratio_is_null_when_no_value_is_verified()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("gold", "paxos", "commodity", 1_000, ValueStatus.Unverified, 50, LiquidityClass.Thin),
        };

        Assert.Null(MarketAggregator.Summarize(rows).Totals.LiquidityRatio);
    }

    [Theory]
    [InlineData(-5.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Unusable_numbers_count_as_absent(double bad)
    {
        var rows = new List<TokenMarketRow>
        {
            Row("a", "x", "stock", bad, ValueStatus.Ok, bad, LiquidityClass.Illiquid),
            Row("b", "x", "stock", 200, ValueStatus.Ok, 20, LiquidityClass.Thin),
        };

        MarketAggregate totals = MarketAggregator.Summarize(rows).Totals;

        Assert.Equal(200, totals.ValueUsd);
        Assert.Equal(20, totals.LiquidityUsd);
        Assert.Equal(1, totals.TokensWithoutTrustedValue);
    }

    [Fact]
    public void Groups_by_asset_type_with_unknown_bucket_and_sorted_by_value()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("nvidia", "xstocks", "stock", 1_000, ValueStatus.Ok, 10, LiquidityClass.Thin),
            Row("spy", "ondo", "etf", 3_000, ValueStatus.Ok, 30, LiquidityClass.Tradable),
            Row("mystery", "ondo", null, 50, ValueStatus.Ok, 5, LiquidityClass.Illiquid),
            Row("amd", "xstocks", "stock", 500, ValueStatus.Ok, 5, LiquidityClass.Thin),
        };

        IReadOnlyList<MarketAggregate> byType = MarketAggregator.Summarize(rows).ByAssetType;

        Assert.Equal("etf,stock," + MarketAggregator.UnknownKey, string.Join(",", byType.Select(a => a.Key)));
        MarketAggregate stock = Find(byType, "stock");
        Assert.Equal(2, stock.TokenCount);
        Assert.Equal(2, stock.RwaCount);
        Assert.Equal(1_500, stock.ValueUsd);
        Assert.Equal(15, stock.LiquidityUsd);
    }

    [Fact]
    public void Groups_by_issuer_and_counts_liquidity_classes()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("nvidia", "xstocks", "stock", 1_000, ValueStatus.Ok, 100_000, LiquidityClass.Tradable),
            Row("tesla", "xstocks", "stock", 1_000, ValueStatus.Ok, 10_000, LiquidityClass.Thin),
            Row("amd", "xstocks", "stock", 1_000, ValueStatus.Ok, 10, LiquidityClass.Illiquid),
            Row("meta", "xstocks", "stock", 1_000, ValueStatus.Ok, null, LiquidityClass.NoData),
            Row("nvidia", "ondo", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Illiquid),
            Row("gold", null, "commodity", 10, ValueStatus.Ok, 1, LiquidityClass.Illiquid),
        };

        IReadOnlyList<MarketAggregate> byIssuer = MarketAggregator.Summarize(rows).ByIssuer;

        MarketAggregate xstocks = Find(byIssuer, "xstocks");
        Assert.Equal(4, xstocks.TokenCount);
        Assert.Equal(1, xstocks.IssuerCount);
        Assert.Equal(1, xstocks.TradableCount);
        Assert.Equal(1, xstocks.ThinCount);
        Assert.Equal(1, xstocks.IlliquidCount);
        Assert.Equal(1, xstocks.NoLiquidityDataCount);
        Assert.Equal("xstocks", byIssuer[0].Key);

        MarketAggregate unknown = Find(byIssuer, MarketAggregator.UnknownKey);
        Assert.Equal(1, unknown.TokenCount);
        Assert.Equal(0, unknown.IssuerCount);
    }

    [Fact]
    public void Counts_rwas_that_exist_in_versions_from_several_issuers()
    {
        var rows = new List<TokenMarketRow>
        {
            // NVIDIA: 2 issuers → multi-issuer. Two tokens of the same issuer count once.
            Row("nvidia", "xstocks", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            Row("nvidia", "ondo", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            // Tesla: one issuer with two tokens → not multi-issuer.
            Row("tesla", "xstocks", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            Row("tesla", "xstocks", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            // Gold: an issuer and a token without issuer → only one known issuer.
            Row("gold", "paxos", "commodity", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            Row("gold", null, "commodity", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
        };

        MarketSummary summary = MarketAggregator.Summarize(rows);

        Assert.Equal(1, summary.MultiIssuerRwaCount);
        Assert.Equal(3, summary.Totals.RwaCount);
        Assert.Equal(3, summary.Totals.IssuerCount);
        Assert.Equal(2, Find(summary.ByRwa, "nvidia").IssuerCount);
        Assert.Equal(2, Find(summary.ByRwa, "tesla").TokenCount);
    }

    [Fact]
    public void Order_is_deterministic_for_equal_values()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("b-rwa", "x", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            Row("a-rwa", "x", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
            Row("c-rwa", "x", "stock", 100, ValueStatus.Ok, 1, LiquidityClass.Thin),
        };

        IReadOnlyList<MarketAggregate> forward = MarketAggregator.Summarize(rows).ByRwa;
        IReadOnlyList<MarketAggregate> reversed = MarketAggregator.Summarize(Enumerable.Reverse(rows)).ByRwa;

        Assert.Equal("a-rwa,b-rwa,c-rwa", string.Join(",", forward.Select(a => a.Key)));
        Assert.Equal(string.Join(",", forward.Select(a => a.Key)), string.Join(",", reversed.Select(a => a.Key)));
    }

    [Fact]
    public void Group_values_add_up_to_the_totals()
    {
        var rows = new List<TokenMarketRow>
        {
            Row("nvidia", "xstocks", "stock", 1_000, ValueStatus.Ok, 10, LiquidityClass.Thin),
            Row("spy", "ondo", "etf", 3_000, ValueStatus.Capped, 30, LiquidityClass.Tradable),
            Row("gold", "paxos", null, 800, ValueStatus.Unverified, 8, LiquidityClass.Thin),
        };

        MarketSummary summary = MarketAggregator.Summarize(rows);

        Assert.Equal(summary.Totals.ValueUsd, summary.ByAssetType.Sum(a => a.ValueUsd));
        Assert.Equal(summary.Totals.ValueUsd, summary.ByIssuer.Sum(a => a.ValueUsd));
        Assert.Equal(summary.Totals.ValueUsd, summary.ByRwa.Sum(a => a.ValueUsd));
        Assert.Equal(summary.Totals.LiquidityUsd, summary.ByRwa.Sum(a => a.LiquidityUsd));
        Assert.Equal(summary.Totals.TokenCount, summary.ByIssuer.Sum(a => a.TokenCount));
    }
}
