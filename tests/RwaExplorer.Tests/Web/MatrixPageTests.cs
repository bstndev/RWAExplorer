using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Tests.Web;

internal static class MatrixTestData
{
    private static int _nextId = 1;

    public static TokenStateRow Token(
        string rwa, string? issuer, double? value, double? liquidity,
        string assetType = "stock", LiquidityClass cls = LiquidityClass.Thin, string? symbol = null,
        double? volume = null, ValueStatus status = ValueStatus.Ok)
    {
        int id = Interlocked.Increment(ref _nextId);
        return new TokenStateRow
        {
            TokenId = id,
            Mint = "Mint" + id,
            Symbol = symbol ?? rwa + "-" + (issuer ?? "none"),
            RwaId = rwa,
            RwaName = rwa.ToUpperInvariant(),
            RwaSymbol = rwa,
            AssetType = assetType,
            IssuerId = issuer,
            IssuerName = issuer?.ToUpperInvariant(),
            SolanaValueUsd = value,
            ValueStatus = status,
            LiquidityUsd = liquidity,
            LiquidityClass = cls,
            Volume24hUsd = volume,
        };
    }

    public static MultiIssuerRwaFact Fact(string rwa, double? share, int versions = 3, int withLiquidity = 2)
    {
        TokenStateRow mostLiquid = Token(rwa, "xstocks", 100, 90, symbol: rwa + "x");
        return new MultiIssuerRwaFact(rwa, rwa.ToUpperInvariant(), 2, versions, withLiquidity, mostLiquid, 90, 100, share);
    }
}

public class MatrixQueryTests
{
    [Fact]
    public void Blank_values_mean_no_filter()
    {
        MatrixFilter filter = MatrixQuery.ToFilter("  ", "", null);

        Assert.Null(filter.AssetType);
        Assert.Null(filter.IssuerId);
        Assert.False(filter.MultiIssuerOnly);
        Assert.False(MatrixQuery.IsFiltered(filter));
        Assert.Equal("/matrix", MatrixQuery.Url(filter));
    }

    [Fact]
    public void Values_are_trimmed_and_the_asset_type_lower_cased()
    {
        MatrixFilter filter = MatrixQuery.ToFilter(" Stock ", " xstocks ", "true");

        Assert.Equal("stock", filter.AssetType);
        Assert.Equal("xstocks", filter.IssuerId);
        Assert.True(filter.MultiIssuerOnly);
        Assert.True(MatrixQuery.IsFiltered(filter));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("on", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("yes please", false)]
    [InlineData(null, false)]
    public void Flags_accept_checkbox_and_boolean_values(string? value, bool expected)
    {
        Assert.Equal(expected, MatrixQuery.IsOn(value));
    }

    [Fact]
    public void Url_round_trips_every_filter_and_escapes_values()
    {
        var filter = new MatrixFilter { AssetType = "stock", IssuerId = "a&b", MultiIssuerOnly = true };

        Assert.Equal("/matrix?type=stock&issuer=a%26b&multi=true", MatrixQuery.Url(filter));
        Assert.Equal("/matrix?type=stock&issuer=a%26b&multi=true&all=true", MatrixQuery.Url(filter, true));
        Assert.Equal("/matrix?all=true", MatrixQuery.Url(MatrixFilter.None, true));
    }
}

public class MatrixPageModelTests
{
    [Fact]
    public void Filter_choices_and_insights_cover_the_whole_market_whatever_the_filter()
    {
        var tokens = new List<TokenStateRow>
        {
            MatrixTestData.Token("nvidia", "xstocks", 1_000, 100),
            MatrixTestData.Token("nvidia", "ondo", 500, 50),
            MatrixTestData.Token("gold", "paxos", 800, 80, assetType: "commodity"),
            MatrixTestData.Token("tesla", "xstocks", 300, 30),
        };

        MatrixPageModel page = MatrixPageModel.Create(tokens, new MatrixFilter { AssetType = "commodity" }, false);

        Assert.Equal("gold", Assert.Single(page.Rows).RwaId);
        Assert.Equal("paxos", Assert.Single(page.ColumnIndexes.Select(i => page.Matrix.Columns[i].IssuerId)));
        Assert.Equal("stock,commodity", string.Join(",", page.AssetTypes.Select(o => o.Value)));
        Assert.Equal("Stocks (2)", page.AssetTypes[0].Label);
        Assert.Equal("xstocks,paxos,ondo", string.Join(",", page.Issuers.Select(o => o.Value)));
        Assert.Equal("XSTOCKS (2 RWAs)", page.Issuers[0].Label);
        Assert.Equal("PAXOS (1 RWA)", page.Issuers[1].Label);
        Assert.StartsWith("1 of 3 RWAs", page.Insights[0].Text, StringComparison.Ordinal);
        Assert.True(page.IsFiltered);
    }

    [Fact]
    public void Shows_the_largest_rows_by_default_and_every_row_on_request()
    {
        var tokens = new List<TokenStateRow>();
        for (int i = 0; i < MatrixPageModel.RowLimit + 5; i++)
        {
            tokens.Add(MatrixTestData.Token("rwa" + i.ToString("000"), "xstocks", 10_000 - i, 10));
        }

        tokens.Add(MatrixTestData.Token("tiny", "ondo", 1, 1));

        MatrixPageModel top = MatrixPageModel.Create(tokens, MatrixFilter.None, false);
        MatrixPageModel all = MatrixPageModel.Create(tokens, MatrixFilter.None, true);

        Assert.Equal(MatrixPageModel.RowLimit, top.Rows.Count);
        Assert.Equal(6, top.HiddenRowCount);
        Assert.Equal("rwa000", top.Rows[0].RwaId);
        Assert.Equal("/matrix?all=true", top.ShowAllUrl);
        // "ondo" only has the smallest RWA, which is not shown: no empty column for it.
        Assert.Single(top.ColumnIndexes);
        Assert.Equal(MatrixPageModel.RowLimit + 6, all.Rows.Count);
        Assert.Equal(0, all.HiddenRowCount);
        Assert.Equal(2, all.ColumnIndexes.Count);
    }

    [Fact]
    public void An_empty_database_has_no_data_and_no_insight()
    {
        MatrixPageModel page = MatrixPageModel.Create(Array.Empty<TokenStateRow>(), MatrixFilter.None, false);

        Assert.False(page.HasData);
        Assert.Empty(page.Rows);
        Assert.Empty(page.Insights);
    }
}

public class MatrixInsightsTests
{
    [Fact]
    public void Coverage_counts_multi_issuer_rwas_and_links_to_the_filtered_view()
    {
        var facts = new MatrixFacts(47, 39, Array.Empty<MultiIssuerRwaFact>());

        MatrixInsight insight = MatrixInsights.Coverage(facts);

        Assert.Equal("39 of 47 RWAs exist in 2+ versions on Solana, from different issuers.", insight.Text);
        Assert.Equal("/matrix?multi=true", insight.Href);
    }

    [Fact]
    public void Coverage_says_so_when_no_rwa_has_two_issuers()
    {
        MatrixInsight insight = MatrixInsights.Coverage(new MatrixFacts(1, 0, Array.Empty<MultiIssuerRwaFact>()));

        Assert.Equal("None of the 1 RWA on Solana is tokenized by more than one issuer.", insight.Text);
        Assert.Equal("/matrix", insight.Href);
    }

    [Fact]
    public void Spotlight_picks_the_most_concentrated_among_the_largest_rwas()
    {
        var facts = new MatrixFacts(10, 7, new List<MultiIssuerRwaFact>
        {
            MatrixTestData.Fact("spy", 0.60),
            MatrixTestData.Fact("nolq", null, withLiquidity: 0),
            MatrixTestData.Fact("one", 1.0, withLiquidity: 1),
            MatrixTestData.Fact("nvidia", 0.92),
            MatrixTestData.Fact("tesla", 0.92),
            MatrixTestData.Fact("qqq", 0.70),
            MatrixTestData.Fact("aapl", 0.50),
            MatrixTestData.Fact("small", 0.99),
        });

        MultiIssuerRwaFact? spotlight = MatrixInsights.Spotlight(facts);

        // Facts without a liquidity split are skipped; "small" is beyond the 5 largest candidates;
        // the tie between nvidia and tesla goes to the larger one (listed first).
        Assert.NotNull(spotlight);
        Assert.Equal("nvidia", spotlight.RwaId);
    }

    [Fact]
    public void Spotlight_sentence_names_the_rwa_the_share_and_the_token_and_links_to_the_row()
    {
        MatrixInsight insight = MatrixInsights.SpotlightSentence(MatrixTestData.Fact("nvidia", 0.923, versions: 4));

        Assert.Equal("For NVIDIA, 1 of 4 versions holds 92.3% of the DEX liquidity on Solana (nvidiax).", insight.Text);
        Assert.Equal("/matrix#rwa-nvidia", insight.Href);
    }

    [Fact]
    public void Dominance_counts_rwas_where_one_version_holds_most_of_the_liquidity()
    {
        var facts = new MatrixFacts(10, 4, new List<MultiIssuerRwaFact>
        {
            MatrixTestData.Fact("a", 0.95),
            MatrixTestData.Fact("b", 0.80),
            MatrixTestData.Fact("c", 0.55),
            MatrixTestData.Fact("d", null, withLiquidity: 0),
        });

        MatrixInsight? insight = MatrixInsights.Dominance(facts);

        Assert.NotNull(insight);
        Assert.Equal("In 2 of 3 RWAs traded in 2+ versions, one version holds 80% or more of the DEX liquidity.", insight.Text);
    }

    [Fact]
    public void Sentences_without_numbers_are_left_out()
    {
        var facts = new MatrixFacts(5, 1, new List<MultiIssuerRwaFact> { MatrixTestData.Fact("a", null, withLiquidity: 0) });

        IReadOnlyList<MatrixInsight> insights = MatrixInsights.Build(facts);

        Assert.Single(insights);
        Assert.Null(MatrixInsights.Spotlight(facts));
        Assert.Null(MatrixInsights.Dominance(facts));
    }

    [Fact]
    public void Builds_the_sentences_from_real_matrix_facts()
    {
        var tokens = new List<TokenStateRow>
        {
            MatrixTestData.Token("nvidia", "xstocks", 1_000, 900, symbol: "NVDAx"),
            MatrixTestData.Token("nvidia", "ondo", 500, 100, symbol: "NVDAon"),
            MatrixTestData.Token("tesla", "xstocks", 300, 30),
        };

        IReadOnlyList<MatrixInsight> insights = MatrixInsights.Build(MatrixBuilder.Facts(tokens));

        Assert.Equal(3, insights.Count);
        Assert.Equal("1 of 2 RWAs exists in 2+ versions on Solana, from different issuers.", insights[0].Text);
        Assert.Equal("For NVIDIA, 1 of 2 versions holds 90.0% of the DEX liquidity on Solana (NVDAx).", insights[1].Text);
        Assert.Equal("In 1 of 1 RWAs traded in 2+ versions, one version holds 80% or more of the DEX liquidity.", insights[2].Text);
    }
}

public class MatrixCellTextTests
{
    [Fact]
    public void Tooltip_lists_every_token_of_the_cell_main_token_first()
    {
        var tokens = new List<TokenStateRow>
        {
            MatrixTestData.Token("gold", "paxos", 200, 10, cls: LiquidityClass.Illiquid, symbol: "PAXG2"),
            MatrixTestData.Token("gold", "paxos", 1_500_000, 250_000, cls: LiquidityClass.Tradable, symbol: "PAXG", volume: 31_000),
        };
        MatrixCell cell = MatrixBuilder.Build(tokens, MatrixFilter.None).Rows.Single().Cells.Single()!;

        string tooltip = MatrixCellText.Tooltip(cell, "Paxos");

        Assert.Equal("PAXG", MatrixCellText.Label(cell));
        Assert.Equal(
            "2 tokens; the colour is the first one's.\n\n"
            + "PAXG · Paxos\nValue: $1.5M\nLiquidity: $250.0k (Tradable)\n24h volume: $31.0k\n\n"
            + "PAXG2 · Paxos\nValue: $200\nLiquidity: $10.00 (Illiquid)\n24h volume: n/a",
            tooltip);
    }

    [Fact]
    public void Tooltip_marks_unverified_values_and_hides_unusable_volumes()
    {
        var tokens = new List<TokenStateRow>
        {
            MatrixTestData.Token("x", "ondo", 5_000, null, cls: LiquidityClass.NoData, symbol: "X",
                volume: -3, status: ValueStatus.Unverified),
        };
        MatrixCell cell = MatrixBuilder.Build(tokens, MatrixFilter.None).Rows.Single().Cells.Single()!;

        Assert.Equal("X · Ondo\nValue: n/a (unverified)\nLiquidity: n/a (No data)\n24h volume: n/a",
            MatrixCellText.Tooltip(cell, "Ondo"));
    }
}
