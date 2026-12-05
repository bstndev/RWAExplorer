using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

public class TokenCatalogTests
{
    private static TokenStateRow Row(
        int id,
        string rwaId = "nvidia",
        string? issuerId = "xstocks",
        string? assetType = "stock",
        double? price = 100,
        double? value = 1_000,
        ValueStatus status = ValueStatus.Ok,
        double? liquidity = 10,
        LiquidityClass liquidityClass = LiquidityClass.Thin,
        double? change = null,
        string? symbol = null)
    {
        return new TokenStateRow
        {
            TokenId = id,
            Mint = "Mint" + id,
            Symbol = symbol ?? "TK" + id,
            Name = "Token " + id,
            RwaId = rwaId,
            RwaName = rwaId == "nvidia" ? "NVIDIA" : "Gold",
            RwaSymbol = rwaId == "nvidia" ? "nvda" : "xau",
            AssetType = assetType,
            IssuerId = issuerId,
            IssuerName = issuerId == null ? null : issuerId + " Inc",
            ReferencePriceUsd = price,
            SolanaValueUsd = value,
            ValueStatus = status,
            LiquidityUsd = liquidity,
            LiquidityClass = liquidityClass,
            PriceChange24hPct = change,
        };
    }

    [Fact]
    public void Filters_combine_and_ignore_case()
    {
        var rows = new[]
        {
            Row(1, issuerId: "xstocks", liquidityClass: LiquidityClass.Tradable),
            Row(2, issuerId: "ondo", liquidityClass: LiquidityClass.Tradable),
            Row(3, issuerId: "xstocks", liquidityClass: LiquidityClass.Thin),
            Row(4, rwaId: "gold", issuerId: "xstocks", assetType: "commodity", liquidityClass: LiquidityClass.Tradable),
        };

        IReadOnlyList<TokenStateRow> kept = TokenCatalog.Filter(rows, new TokenListFilter
        {
            IssuerIds = new List<string> { "XSTOCKS" },
            LiquidityClasses = new[] { LiquidityClass.Tradable },
            AssetTypes = new List<string> { "Stock" },
        });

        Assert.Equal("1", string.Join(",", kept.Select(r => r.TokenId)));
        Assert.Equal("4", string.Join(",", TokenCatalog.Filter(rows, new TokenListFilter { RwaId = "gold" }).Select(r => r.TokenId)));
    }

    [Fact]
    public void Several_issuers_match_any_of_them()
    {
        var rows = new[] { Row(1, issuerId: "xstocks"), Row(2, issuerId: "ondo"), Row(3, issuerId: "paxos") };

        IReadOnlyList<TokenStateRow> kept = TokenCatalog.Filter(rows, new TokenListFilter { IssuerIds = new List<string> { "ondo", "paxos" } });

        Assert.Equal("2,3", string.Join(",", kept.Select(r => r.TokenId).OrderBy(id => id)));
    }

    [Fact]
    public void Unknown_issuer_and_asset_type_have_their_own_key()
    {
        var rows = new[] { Row(1, issuerId: null, assetType: null), Row(2) };

        Assert.Equal(1, TokenCatalog.Filter(rows, new TokenListFilter { IssuerIds = new List<string> { MarketAggregator.UnknownKey } }).Single().TokenId);
        Assert.Equal(1, TokenCatalog.Filter(rows, new TokenListFilter { AssetTypes = new List<string> { MarketAggregator.UnknownKey } }).Single().TokenId);
    }

    [Fact]
    public void Search_looks_in_symbols_names_issuer_and_mint()
    {
        var rows = new[] { Row(1, symbol: "nvdax"), Row(2, rwaId: "gold", issuerId: "paxos", symbol: "paxg") };

        Assert.Equal(1, TokenCatalog.Filter(rows, new TokenListFilter { Query = "NVDA" }).Single().TokenId);
        Assert.Equal(2, TokenCatalog.Filter(rows, new TokenListFilter { Query = "paxos inc" }).Single().TokenId);
        Assert.Equal(2, TokenCatalog.Filter(rows, new TokenListFilter { Query = "mint2" }).Single().TokenId);
        Assert.Empty(TokenCatalog.Filter(rows, new TokenListFilter { Query = "nothing like this" }));
    }

    [Fact]
    public void Orders_by_verified_value_then_liquidity_with_unknowns_last()
    {
        var rows = new[]
        {
            Row(1, value: 500, status: ValueStatus.Unverified, liquidity: 99),
            Row(2, value: 100, liquidity: 1),
            Row(3, value: 900),
            Row(4, value: null, status: ValueStatus.NoData, liquidity: null),
            Row(5, value: 100, liquidity: 50),
        };

        IReadOnlyList<TokenStateRow> ordered = TokenCatalog.Filter(rows, TokenListFilter.None);

        Assert.Equal("3,5,2,1,4", string.Join(",", ordered.Select(r => r.TokenId)));
    }

    [Theory]
    [InlineData("tradable", LiquidityClass.Tradable)]
    [InlineData(" Thin ", LiquidityClass.Thin)]
    [InlineData("ILLIQUID", LiquidityClass.Illiquid)]
    [InlineData("nodata", LiquidityClass.NoData)]
    public void Liquidity_class_keys_round_trip(string key, LiquidityClass expected)
    {
        Assert.Equal(expected, TokenCatalog.ParseClass(key));
        Assert.Equal(expected, TokenCatalog.ParseClass(TokenCatalog.ClassKey(expected)));
    }

    [Fact]
    public void Unknown_class_key_means_no_filter()
    {
        Assert.Null(TokenCatalog.ParseClass("liquid"));
        Assert.Null(TokenCatalog.ParseClass(""));
        Assert.Null(TokenCatalog.ParseClass(null));
    }

    [Fact]
    public void Median_skips_missing_values_and_handles_even_counts()
    {
        Assert.Equal(2, TokenCatalog.Median(new double?[] { 3, null, 1, 2 }));
        Assert.Equal(2.5, TokenCatalog.Median(new double?[] { 4, 1, 3, 2 }));
        Assert.Equal(7, TokenCatalog.Median(new double?[] { double.NaN, 7 }));
        Assert.Null(TokenCatalog.Median(new double?[] { null, double.PositiveInfinity }));
        Assert.Null(TokenCatalog.Median(Array.Empty<double?>()));
    }

    [Fact]
    public void Deviation_from_median_is_relative_and_unknown_without_a_price()
    {
        Assert.Equal(0.1, TokenCatalog.DeviationFromMedian(110, 100)!.Value, 10);
        Assert.Equal(-0.05, TokenCatalog.DeviationFromMedian(95, 100)!.Value, 10);
        Assert.Null(TokenCatalog.DeviationFromMedian(null, 100));
        Assert.Null(TokenCatalog.DeviationFromMedian(100, null));
        Assert.Null(TokenCatalog.DeviationFromMedian(100, 0));
        Assert.Null(TokenCatalog.DeviationFromMedian(0, 100));
    }

    [Fact]
    public void Versions_are_compared_with_their_median_price()
    {
        var versions = new[]
        {
            Row(1, price: 100, value: 300),
            Row(2, price: 102, value: 200),
            Row(3, price: 110, value: 100),
            Row(4, price: null, value: 50),
        };

        RwaVersionComparison comparison = TokenCatalog.CompareVersions(versions);

        Assert.Equal(102, comparison.MedianPriceUsd);
        Assert.Equal("1,2,3,4", string.Join(",", comparison.Versions.Select(v => v.Token.TokenId)));
        Assert.Equal(-2.0 / 102, comparison.Versions[0].DeviationVsMedian!.Value, 10);
        Assert.Equal(0, comparison.Versions[1].DeviationVsMedian!.Value, 10);
        Assert.Null(comparison.Versions[3].DeviationVsMedian);
    }

    [Fact]
    public void A_single_priced_version_has_no_deviation_from_itself()
    {
        RwaVersionComparison comparison = TokenCatalog.CompareVersions(new[] { Row(1, price: 42) });

        Assert.Equal(42, comparison.MedianPriceUsd);
        Assert.Equal(0, comparison.Versions.Single().DeviationVsMedian);
    }

    [Fact]
    public void Change_24h_of_a_group_is_the_median_of_known_changes()
    {
        var rows = new[] { Row(1, change: 1.0), Row(2, change: 3.0), Row(3, change: null), Row(4, change: -10.0) };

        Assert.Equal(1.0, TokenCatalog.MedianChange24hPct(rows));
        Assert.Null(TokenCatalog.MedianChange24hPct(new[] { Row(1) }));
    }

    [Fact]
    public void Best_class_prefers_tradable_then_thin_then_illiquid()
    {
        Assert.Equal(LiquidityClass.Thin, TokenCatalog.BestClass(new[]
        {
            Row(1, liquidityClass: LiquidityClass.Illiquid),
            Row(2, liquidityClass: LiquidityClass.Thin),
            Row(3, liquidityClass: LiquidityClass.NoData),
        }));
        Assert.Equal(LiquidityClass.NoData, TokenCatalog.BestClass(Array.Empty<TokenStateRow>()));
    }

    [Fact]
    public void Coverage_counts_why_values_are_left_out()
    {
        var rows = new[]
        {
            Row(1, status: ValueStatus.Ok),
            Row(2, status: ValueStatus.Capped),
            Row(3, status: ValueStatus.Unverified),
            Row(4, value: null, status: ValueStatus.NoData),
            Row(5, value: double.NaN, status: ValueStatus.Ok),
        };

        ValueCoverage coverage = TokenCatalog.Coverage(rows);

        Assert.Equal(2, coverage.Verified);
        Assert.Equal(1, coverage.Unverified);
        Assert.Equal(2, coverage.NoData);
        Assert.Equal(3, coverage.Excluded);
        Assert.Equal(5, coverage.Total);
    }
}

public class TokenHistoryPointTests
{
    private static readonly DateTime T0 = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Uses_the_reference_price_first_and_only_verified_values()
    {
        TokenHistoryPoint p = TokenHistoryPoint.From(T0, 100, 120, 5_000, ValueStatus.Ok);
        Assert.Equal(100, p.PriceUsd);
        Assert.Equal(5_000, p.ValueUsd);

        TokenHistoryPoint q = TokenHistoryPoint.From(T0, null, 120, 5_000, ValueStatus.Unverified);
        Assert.Equal(120, q.PriceUsd);
        Assert.Null(q.ValueUsd);

        TokenHistoryPoint r = TokenHistoryPoint.From(T0, 0, double.NaN, -1, ValueStatus.Capped);
        Assert.Null(r.PriceUsd);
        Assert.Null(r.ValueUsd);
    }

    [Fact]
    public void Thinning_keeps_first_and_last_and_never_invents_points()
    {
        List<TokenHistoryPoint> points = Enumerable.Range(0, 1_000)
            .Select(i => new TokenHistoryPoint(T0.AddHours(i), i, null))
            .ToList();

        IReadOnlyList<TokenHistoryPoint> thin = TokenHistoryPoint.Thin(points, 100);

        Assert.Equal(100, thin.Count);
        Assert.Equal(points[0], thin[0]);
        Assert.Equal(points[points.Count - 1], thin[thin.Count - 1]);
        Assert.All(thin, p => Assert.Contains(p, points));
        Assert.Equal(thin.OrderBy(p => p.AtUtc), thin);
    }

    [Fact]
    public void Short_histories_are_returned_as_they_are()
    {
        var points = new[] { new TokenHistoryPoint(T0, 1, 2) };
        Assert.Same(points, TokenHistoryPoint.Thin(points, 10));
    }
}
