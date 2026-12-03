using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Tests.Analytics;

public class DailySeriesTests
{
    private static readonly DateOnly D1 = new(2026, 12, 1);
    private static readonly DateOnly D2 = new(2026, 12, 2);
    private static readonly DateOnly D3 = new(2026, 12, 3);

    private static DateTime At(DateOnly day, int hour) => day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);

    [Fact]
    public void Daily_close_is_the_last_point_of_each_utc_day_and_today_is_excluded()
    {
        var closes = DailySeries.DailyCloses(
            [(At(D1, 1), 10), (At(D1, 23), 11), (At(D2, 5), 20), (At(D3, 2), 30)],
            endExclusive: D3);

        Assert.Equal([D1, D2], closes.Keys);
        Assert.Equal(11, closes[D1]);
        Assert.Equal(20, closes[D2]);
    }

    [Fact]
    public void Non_finite_points_are_ignored_never_turned_into_zero()
    {
        var closes = DailySeries.DailyCloses([(At(D1, 1), double.NaN), (At(D2, 1), 5)], D3);

        Assert.Equal([D2], closes.Keys);
    }

    [Fact]
    public void Unix_ms_pairs_skip_malformed_entries()
    {
        var ms = new DateTimeOffset(At(D1, 12)).ToUnixTimeMilliseconds();

        var points = DailySeries.FromUnixMs([[ms, 1.5], [ms], [ms, double.NaN]]).ToList();

        Assert.Single(points);
        Assert.Equal(At(D1, 12), points[0].AtUtc);
    }

    [Fact]
    public void Full_coverage_sums_every_token()
    {
        var sum = DailySeries.Sum([Series((D1, 10), (D2, 10)), Series((D1, 5), (D2, 6))]);

        Assert.Equal(15, sum[D1].Sum);
        Assert.Equal(16, sum[D2].Sum);
        Assert.Equal(2, sum[D2].Count);
    }

    [Fact]
    public void A_day_with_a_missing_token_gets_no_point_rather_than_a_low_total()
    {
        // Token B exists on D1 and D3 but has no value on D2: coverage 50 % on D2.
        var sum = DailySeries.Sum([Series((D1, 10), (D2, 10), (D3, 10)), Series((D1, 100), (D3, 100))]);

        Assert.Equal([D1, D3], sum.Keys);
        Assert.Equal(110, sum[D3].Sum);
    }

    [Fact]
    public void A_token_is_not_expected_before_it_exists()
    {
        // Token B appears on D2 (new listing): D1 is still complete.
        var sum = DailySeries.Sum([Series((D1, 10), (D2, 10)), Series((D2, 5))]);

        Assert.Equal(10, sum[D1].Sum);
        Assert.Equal(1, sum[D1].Expected);
        Assert.Equal(15, sum[D2].Sum);
    }

    [Fact]
    public void An_explicit_expected_range_marks_missing_data_as_missing()
    {
        // Token B's fetch failed: no value at all, but expected on D1..D2 → both days dropped.
        var failed = new TokenDailySeries(new Dictionary<DateOnly, double>(), D1, D2);

        var sum = DailySeries.Sum([Series((D1, 10), (D2, 10)), failed]);

        Assert.Empty(sum);
    }

    [Fact]
    public void Coverage_threshold_is_inclusive()
    {
        // 9 of 10 tokens present = exactly 90 % → published.
        var tokens = Enumerable.Range(0, 10)
            .Select(i => i == 0 ? Series((D1, 1), (D3, 1)) : Series((D1, 1), (D2, 1), (D3, 1)))
            .ToList();

        var sum = DailySeries.Sum(tokens);

        Assert.Equal(9, sum[D2].Count);
        Assert.Equal(10, sum[D2].Expected);
    }

    [Theory]
    [InlineData(100.0, 110.0, 0.1)]
    [InlineData(100.0, 90.0, -0.1)]
    public void Change_between_two_known_values(double from, double to, double expected) =>
        Assert.Equal(expected, DailySeries.Change(from, to)!.Value, 10);

    [Theory]
    [InlineData(null, 110.0)]
    [InlineData(100.0, null)]
    [InlineData(0.0, 110.0)]
    public void Change_is_unknown_when_an_end_is_missing(double? from, double? to) =>
        Assert.Null(DailySeries.Change(from, to));

    private static TokenDailySeries Series(params (DateOnly Day, double Value)[] points) =>
        new(points.ToDictionary(p => p.Day, p => p.Value));
}
