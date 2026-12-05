using Microsoft.AspNetCore.Http;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Navigation;

namespace RwaExplorer.Tests.Web;

public class LiquidityTextTests
{
    [Fact]
    public void Every_reason_has_a_sentence()
    {
        foreach (LiquidityReason reason in Enum.GetValues<LiquidityReason>())
        {
            Assert.False(string.IsNullOrWhiteSpace(LiquidityText.Describe(reason)), reason.ToString());
        }
    }

    private static readonly string[] ClassKeys = new[] { "tradable", "thin", "illiquid", "nodata" };

    [Fact]
    public void Every_class_has_a_label_a_css_class_and_a_definition()
    {
        foreach (LiquidityClass liquidityClass in Enum.GetValues<LiquidityClass>())
        {
            Assert.False(string.IsNullOrWhiteSpace(LiquidityText.Label(liquidityClass)));
            Assert.Contains(LiquidityText.CssClass(liquidityClass), ClassKeys);
            Assert.False(string.IsNullOrWhiteSpace(LiquidityText.Definition(liquidityClass)));
        }
    }

    [Fact]
    public void Sentences_use_the_published_thresholds()
    {
        Assert.Contains("$50k", LiquidityText.Describe(LiquidityReason.LowRatio), StringComparison.Ordinal);
        Assert.Contains("2.0%", LiquidityText.Describe(LiquidityReason.LowRatio), StringComparison.Ordinal);
        Assert.Contains("$1k", LiquidityText.Describe(LiquidityReason.LowVolume), StringComparison.Ordinal);
    }
}

public class DataFreshnessTests
{
    private static readonly DateTime Now = new DateTime(2026, 12, 4, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Recent_data_shows_its_age()
    {
        var freshness = new DataFreshness(Now.AddMinutes(-12), Now);

        Assert.False(freshness.IsStale);
        Assert.Equal("Updated 12 min ago", freshness.Text);
    }

    [Fact]
    public void Old_data_shows_its_date()
    {
        var freshness = new DataFreshness(Now.AddHours(-5), Now);

        Assert.True(freshness.IsStale);
        Assert.Equal("Data as of 4 Dec 2026, 09:00 UTC", freshness.Text);
    }

    [Fact]
    public void No_data_says_so()
    {
        var freshness = new DataFreshness(null, Now);

        Assert.False(freshness.HasData);
        Assert.Equal("No market data yet", freshness.Text);
    }
}

public class SiteNavTests
{
    [Theory]
    [InlineData("/", "Dashboard")]
    [InlineData("/Home/Index", "Dashboard")]
    [InlineData("/rwas", "RWAs")]
    [InlineData("/rwa/nvidia", "RWAs")]
    [InlineData("/token/XsC9qvGR", "Tokens")]
    [InlineData("/issuer/ondo", "Issuers")]
    public void Exactly_one_entry_is_active(string path, string expected)
    {
        List<NavItem> active = SiteNav.Items.Where(i => SiteNav.IsActive(i, new PathString(path))).ToList();

        Assert.Single(active);
        Assert.Equal(expected, active[0].Label);
    }

    [Fact]
    public void Unknown_pages_activate_nothing()
    {
        Assert.DoesNotContain(SiteNav.Items, i => SiteNav.IsActive(i, new PathString("/about")));
        Assert.DoesNotContain(SiteNav.Items, i => SiteNav.IsActive(i, new PathString("/rwasomething")));
        Assert.DoesNotContain(SiteNav.Items, i => SiteNav.IsActive(i, new PathString("/report/2026-12-04")));
    }
}

public class HomeIndexModelTests
{
    [Fact]
    public void Tiles_show_na_rather_than_zero_when_there_is_no_verified_value()
    {
        var rows = new List<TokenMarketRow>
        {
            new TokenMarketRow(1, "nvidia", "stock", "xstocks", null, ValueStatus.Unverified, 10_000, LiquidityClass.Thin),
        };
        var model = HomeModelTestData.Model(MarketAggregator.Summarize(rows));

        KpiTileModel liquidity = model.Tiles.Single(t => t.Label == "Onchain liquidity");
        Assert.Equal("$10.0k", liquidity.Value);
        Assert.Equal("Liquidity / value: n/a", liquidity.Hint);
    }
}
