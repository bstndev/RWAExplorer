using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Tests.Analytics;

public class MatrixBuilderTests
{
    private static int _nextId = 1;

    private static TokenStateRow Token(
        string rwa, string? issuer, double? value, double? liquidity,
        ValueStatus status = ValueStatus.Ok, LiquidityClass cls = LiquidityClass.Thin, string assetType = "stock",
        bool anomaly = false, int? id = null)
    {
        int tokenId = id ?? _nextId++;
        return new TokenStateRow
        {
            TokenId = tokenId,
            Mint = "Mint" + tokenId,
            Symbol = rwa.ToUpperInvariant() + "-" + (issuer ?? "none"),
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
            PriceAnomaly = anomaly,
        };
    }

    private static string Keys(IEnumerable<string> keys)
    {
        return string.Join(",", keys);
    }

    [Fact]
    public void Empty_input_gives_an_empty_matrix()
    {
        RwaIssuerMatrix matrix = MatrixBuilder.Build(Array.Empty<TokenStateRow>(), MatrixFilter.None);

        Assert.Empty(matrix.Columns);
        Assert.Empty(matrix.Rows);
        Assert.Equal(0, matrix.Facts.RwaCount);
        Assert.Equal(0, matrix.Facts.MultiIssuerRwaCount);
    }

    [Fact]
    public void Groups_tokens_into_rwa_rows_and_issuer_columns()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 100),
            Token("nvidia", "ondo", 500, 50),
            Token("tesla", "xstocks", 300, 30),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, MatrixFilter.None);

        Assert.Equal("xstocks,ondo", Keys(matrix.Columns.Select(c => c.IssuerId)));
        Assert.Equal("nvidia,tesla", Keys(matrix.Rows.Select(r => r.RwaId)));

        MatrixRow nvidia = matrix.Rows[0];
        Assert.Equal(2, nvidia.Cells.Count);
        Assert.Equal(2, nvidia.IssuerCount);
        Assert.Equal(1_500, nvidia.ValueUsd);
        Assert.Equal(150, nvidia.LiquidityUsd);
        Assert.Equal(500, nvidia.CellFor("ondo")!.ValueUsd);

        MatrixRow tesla = matrix.Rows[1];
        Assert.NotNull(tesla.Cells[0]);
        Assert.Null(tesla.Cells[1]);
        Assert.Null(tesla.CellFor("ondo"));

        MatrixColumn xstocks = matrix.Columns[0];
        Assert.Equal("XSTOCKS", xstocks.IssuerName);
        Assert.Equal(2, xstocks.RwaCount);
        Assert.Equal(2, xstocks.TokenCount);
        Assert.Equal(1_300, xstocks.ValueUsd);
    }

    [Fact]
    public void A_cell_holds_every_token_of_the_issuer_main_token_first()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("gold", "paxos", 200, 10, cls: LiquidityClass.Illiquid, id: 901),
            Token("gold", "paxos", 800, 5, cls: LiquidityClass.Tradable, id: 902, anomaly: true),
            Token("gold", "paxos", null, 50, status: ValueStatus.NoData, cls: LiquidityClass.Thin, id: 903),
        };

        MatrixCell cell = MatrixBuilder.Build(tokens, MatrixFilter.None).Rows.Single().CellFor("paxos")!;

        Assert.Equal(3, cell.TokenCount);
        Assert.Equal("902,901,903", Keys(cell.Tokens.Select(t => t.TokenId.ToString())));
        Assert.Equal(902, cell.Main.TokenId);
        Assert.Equal(LiquidityClass.Tradable, cell.LiquidityClass);
        Assert.Equal(1_000, cell.ValueUsd);
        Assert.Equal(65, cell.LiquidityUsd);
        Assert.True(cell.HasPriceAnomaly);
        Assert.True(cell.HasUnverifiedValue);
    }

    [Fact]
    public void Missing_data_gives_null_totals_not_zero()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("mystery", "xstocks", 9_999, null, status: ValueStatus.Unverified, cls: LiquidityClass.NoData),
            Token("nvidia", "xstocks", 100, double.NaN),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, MatrixFilter.None);

        MatrixRow mystery = matrix.Rows.Single(r => r.RwaId == "mystery");
        Assert.Null(mystery.ValueUsd);
        Assert.Null(mystery.LiquidityUsd);
        Assert.Null(mystery.CellFor("xstocks")!.ValueUsd);

        MatrixRow nvidia = matrix.Rows.Single(r => r.RwaId == "nvidia");
        Assert.Equal(100, nvidia.ValueUsd);
        Assert.Null(nvidia.LiquidityUsd);

        // A row with a known value comes before a row whose value is unknown.
        Assert.Equal("nvidia,mystery", Keys(matrix.Rows.Select(r => r.RwaId)));
    }

    [Fact]
    public void Tokens_without_issuer_go_to_a_last_unknown_column()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("gold", null, 5_000, 10),
            Token("gold", "paxos", 100, 10),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, MatrixFilter.None);

        Assert.Equal("paxos," + MarketAggregator.UnknownKey, Keys(matrix.Columns.Select(c => c.IssuerId)));
        Assert.Equal(MatrixBuilder.UnknownIssuerName, matrix.Columns[1].IssuerName);
        // Only known issuers count: gold is not a multi-issuer RWA.
        Assert.Equal(1, matrix.Rows[0].IssuerCount);
        Assert.Equal(0, matrix.Facts.MultiIssuerRwaCount);
    }

    [Fact]
    public void Filters_by_asset_type_case_insensitively()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 100),
            Token("gold", "paxos", 2_000, 100, assetType: "commodity"),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, new MatrixFilter { AssetType = "Commodity" });

        Assert.Equal("gold", Keys(matrix.Rows.Select(r => r.RwaId)));
        Assert.Equal("paxos", Keys(matrix.Columns.Select(c => c.IssuerId)));
    }

    [Fact]
    public void Issuer_filter_keeps_the_rwas_of_that_issuer_with_their_other_issuers()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 100),
            Token("nvidia", "ondo", 500, 50),
            Token("tesla", "xstocks", 300, 30),
            Token("spy", "ondo", 3_000, 30),
            Token("gold", "paxos", 2_000, 100),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, new MatrixFilter { IssuerId = "xstocks" });

        Assert.Equal("nvidia,tesla", Keys(matrix.Rows.Select(r => r.RwaId)));
        // Column totals cover only the rows shown: ondo is 500 here, not 3,500.
        Assert.Equal("xstocks,ondo", Keys(matrix.Columns.Select(c => c.IssuerId)));
        Assert.Equal(500, matrix.Columns[1].ValueUsd);
    }

    [Fact]
    public void Multi_issuer_filter_keeps_rwas_with_two_or_more_issuers()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 100),
            Token("nvidia", "ondo", 500, 50),
            // Two tokens from the same issuer: still a single issuer.
            Token("tesla", "xstocks", 300, 30),
            Token("tesla", "xstocks", 300, 30),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, new MatrixFilter { MultiIssuerOnly = true });

        Assert.Equal("nvidia", Keys(matrix.Rows.Select(r => r.RwaId)));
        // Facts describe the whole market, whatever the filter.
        Assert.Equal(2, matrix.Facts.RwaCount);
        Assert.Equal(1, matrix.Facts.MultiIssuerRwaCount);
    }

    [Fact]
    public void Blank_filters_are_ignored()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 100),
            Token("gold", "paxos", 2_000, 100, assetType: "commodity"),
        };

        RwaIssuerMatrix matrix = MatrixBuilder.Build(tokens, new MatrixFilter { AssetType = " ", IssuerId = "" });

        Assert.Equal(2, matrix.Rows.Count);
    }

    [Fact]
    public void Order_is_deterministic_for_equal_values()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("b-rwa", "issuer-b", 100, 1),
            Token("a-rwa", "issuer-c", 100, 1),
            Token("c-rwa", "issuer-a", 100, 1),
        };

        RwaIssuerMatrix forward = MatrixBuilder.Build(tokens, MatrixFilter.None);
        RwaIssuerMatrix reversed = MatrixBuilder.Build(Enumerable.Reverse(tokens), MatrixFilter.None);

        Assert.Equal("a-rwa,b-rwa,c-rwa", Keys(forward.Rows.Select(r => r.RwaId)));
        Assert.Equal("issuer-a,issuer-b,issuer-c", Keys(forward.Columns.Select(c => c.IssuerId)));
        Assert.Equal(Keys(forward.Rows.Select(r => r.RwaId)), Keys(reversed.Rows.Select(r => r.RwaId)));
        Assert.Equal(Keys(forward.Columns.Select(c => c.IssuerId)), Keys(reversed.Columns.Select(c => c.IssuerId)));
    }

    [Fact]
    public void Facts_give_the_liquidity_share_of_the_most_liquid_version()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, 600, id: 1),
            Token("nvidia", "ondo", 500, 300, id: 2),
            Token("nvidia", "backpack", 100, 100, id: 3),
            // Unknown liquidity: left out of the total, counted as a version.
            Token("nvidia", "kraken", 100, null, id: 4),
            Token("tesla", "xstocks", 300, 30, id: 5),
        };

        MatrixFacts facts = MatrixBuilder.Facts(tokens);

        Assert.Equal(2, facts.RwaCount);
        Assert.Equal(1, facts.MultiIssuerRwaCount);
        MultiIssuerRwaFact nvidia = facts.MultiIssuerRwas.Single();
        Assert.Equal(4, nvidia.IssuerCount);
        Assert.Equal(4, nvidia.VersionCount);
        Assert.Equal(3, nvidia.VersionsWithLiquidityData);
        Assert.Equal(1, nvidia.MostLiquid!.TokenId);
        Assert.Equal(600, nvidia.MostLiquidUsd);
        Assert.Equal(1_000, nvidia.TotalLiquidityUsd);
        Assert.Equal(0.6, nvidia.MostLiquidShare!.Value, 6);
    }

    [Fact]
    public void Liquidity_share_is_null_when_total_liquidity_is_unknown_or_zero()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("nvidia", "xstocks", 1_000, null),
            Token("nvidia", "ondo", 500, null),
            Token("gold", "paxos", 1_000, 0),
            Token("gold", "tether", 500, 0),
        };

        MatrixFacts facts = MatrixBuilder.Facts(tokens);

        MultiIssuerRwaFact nvidia = facts.MultiIssuerRwas.Single(f => f.RwaId == "nvidia");
        Assert.Null(nvidia.MostLiquid);
        Assert.Null(nvidia.TotalLiquidityUsd);
        Assert.Null(nvidia.MostLiquidShare);

        MultiIssuerRwaFact gold = facts.MultiIssuerRwas.Single(f => f.RwaId == "gold");
        Assert.Equal(0, gold.TotalLiquidityUsd);
        Assert.Null(gold.MostLiquidShare);
    }

    [Fact]
    public void Facts_list_multi_issuer_rwas_by_value_then_id()
    {
        var tokens = new List<TokenStateRow>
        {
            Token("b-rwa", "x", 100, 1),
            Token("b-rwa", "y", 100, 1),
            Token("a-rwa", "x", 100, 1),
            Token("a-rwa", "y", 100, 1),
            Token("c-rwa", "x", 900, 1),
            Token("c-rwa", "y", 900, 1),
        };

        MatrixFacts facts = MatrixBuilder.Facts(tokens);

        Assert.Equal("c-rwa,a-rwa,b-rwa", Keys(facts.MultiIssuerRwas.Select(f => f.RwaId)));
    }
}
