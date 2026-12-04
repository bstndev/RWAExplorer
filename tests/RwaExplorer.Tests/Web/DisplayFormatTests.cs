using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Tests.Web;

public class DisplayFormatTests
{
    [Theory]
    [InlineData(873_200_000d, "$873.2M")]
    [InlineData(51_400d, "$51.4k")]
    [InlineData(1_000d, "$1.0k")]
    [InlineData(999_960d, "$1.0M")]
    [InlineData(999_940d, "$999.9k")]
    [InlineData(1_234_000_000d, "$1.2B")]
    [InlineData(12.345d, "$12.35")]
    [InlineData(0.42d, "$0.42")]
    [InlineData(450d, "$450")]
    [InlineData(0.004d, "<$0.01")]
    [InlineData(0d, "$0")]
    [InlineData(-2_500_000d, "-$2.5M")]
    public void Usd_is_compact(double value, string expected)
    {
        Assert.Equal(expected, DisplayFormat.Usd(value));
    }

    [Theory]
    [InlineData(50_000d, "$50k")]
    [InlineData(5_000d, "$5k")]
    [InlineData(1_000d, "$1k")]
    [InlineData(2_400_000d, "$2M")]
    public void UsdRound_has_no_decimals_above_one_thousand(double value, string expected)
    {
        Assert.Equal(expected, DisplayFormat.UsdRound(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Missing_numbers_are_never_shown_as_zero(double? value)
    {
        Assert.Equal("n/a", DisplayFormat.Usd(value));
        Assert.Equal("n/a", DisplayFormat.UsdRound(value));
        Assert.Equal("n/a", DisplayFormat.Ratio(value));
        Assert.Equal("n/a", DisplayFormat.Change(value));
        Assert.Equal("", DisplayFormat.Raw(value));
    }

    [Theory]
    [InlineData(0.044d, "4.4%")]
    [InlineData(0.02d, "2.0%")]
    [InlineData(0.0004d, "0.04%")]
    [InlineData(0d, "0.0%")]
    [InlineData(1.5d, "150.0%")]
    public void Ratio_is_a_percentage(double fraction, string expected)
    {
        Assert.Equal(expected, DisplayFormat.Ratio(fraction));
    }

    [Theory]
    [InlineData(3.24d, "+3.2%")]
    [InlineData(-1.5d, "-1.5%")]
    [InlineData(0.04d, "0.0%")]
    [InlineData(-0.04d, "0.0%")]
    public void Change_has_a_sign(double percent, string expected)
    {
        Assert.Equal(expected, DisplayFormat.Change(percent));
    }

    [Fact]
    public void Count_has_thousands_separators()
    {
        Assert.Equal("1,436", DisplayFormat.Count(1436));
        Assert.Equal("0", DisplayFormat.Count(0));
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(30, "just now")]
    [InlineData(60, "1 min ago")]
    [InlineData(12 * 60 + 59, "12 min ago")]
    [InlineData(3600, "1 h ago")]
    [InlineData(5 * 3600, "5 h ago")]
    [InlineData(24 * 3600, "1 day ago")]
    [InlineData(3 * 24 * 3600, "3 days ago")]
    [InlineData(-120, "just now")]
    public void Relative_age(int seconds, string expected)
    {
        var now = new DateTime(2026, 12, 4, 14, 0, 0, DateTimeKind.Utc);

        Assert.Equal(expected, DisplayFormat.Relative(now.AddSeconds(-seconds), now));
    }

    [Fact]
    public void Dates_are_spelled_out_in_utc()
    {
        var at = new DateTime(2026, 12, 4, 14, 5, 0, DateTimeKind.Utc);

        Assert.Equal("4 Dec 2026, 14:05 UTC", DisplayFormat.DateTimeUtc(at));
        Assert.Equal("2026-12-04T14:05:00Z", DisplayFormat.IsoUtc(at));
    }

    [Theory]
    [InlineData("stock", "Stocks")]
    [InlineData("etf", "ETFs")]
    [InlineData("commodity", "Commodities")]
    [InlineData("real_estate", "Real estate")]
    [InlineData("unknown", "Other")]
    [InlineData(null, "Other")]
    public void Asset_type_names(string? assetType, string expected)
    {
        Assert.Equal(expected, DisplayFormat.AssetType(assetType));
    }
}
