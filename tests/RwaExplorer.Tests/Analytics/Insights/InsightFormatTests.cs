using RwaExplorer.Core.Analytics.Insights;

namespace RwaExplorer.Tests.Analytics.Insights;

public class InsightFormatTests
{
    [Theory]
    [InlineData(0, "$0")]
    [InlineData(950, "$950")]
    [InlineData(999.4, "$999")]
    [InlineData(999.6, "$1k")]
    [InlineData(1_500, "$1.5k")]
    [InlineData(850_000, "$850k")]
    [InlineData(999_499, "$999k")]
    [InlineData(999_999, "$1M")]
    [InlineData(1_234_567, "$1.2M")]
    [InlineData(2_000_000, "$2M")]
    [InlineData(1_550_000_000, "$1.6B")]
    [InlineData(-850_000, "-$850k")]
    public void Money_is_compact(double usd, string expected)
    {
        Assert.Equal(expected, InsightFormat.Money(usd));
    }

    [Theory]
    [InlineData(180.254, "$180.25")]
    [InlineData(1_234.5, "$1,234.50")]
    [InlineData(0.0042131, "$0.004213")]
    public void Price_keeps_cents_or_small_decimals(double usd, string expected)
    {
        Assert.Equal(expected, InsightFormat.Price(usd));
    }

    [Theory]
    [InlineData(12.345, "+12.3%")]
    [InlineData(-4, "-4.0%")]
    [InlineData(0, "0.0%")]
    [InlineData(-0.01, "0.0%")]
    [InlineData(0.01, "0.0%")]
    public void Signed_percent_has_one_decimal_and_a_sign(double pct, string expected)
    {
        Assert.Equal(expected, InsightFormat.SignedPercent(pct));
    }

    [Fact]
    public void Lists_are_cut_after_the_maximum()
    {
        Assert.Equal("A", InsightFormat.List(new List<string> { "A" }, 3));
        Assert.Equal("A, B, C", InsightFormat.List(new List<string> { "A", "B", "C" }, 3));
        Assert.Equal("A, B and 2 more", InsightFormat.List(new List<string> { "A", "B", "C", "D" }, 2));
    }

    [Fact]
    public void Count_picks_singular_or_plural()
    {
        Assert.Equal("1 token", InsightFormat.Count(1, "token", "tokens"));
        Assert.Equal("0 tokens", InsightFormat.Count(0, "token", "tokens"));
        Assert.Equal("47 tokens", InsightFormat.Count(47, "token", "tokens"));
    }
}
