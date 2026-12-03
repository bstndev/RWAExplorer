using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Tests.Analytics;

public class DailySeriesTests
{
    private static readonly DateOnly D1 = new DateOnly(2026, 12, 1);
    private static readonly DateOnly D2 = new DateOnly(2026, 12, 2);
    private static readonly DateOnly D3 = new DateOnly(2026, 12, 3);

    [Fact]
    public void Daily_close_is_the_last_point_of_each_utc_day_and_today_is_excluded()
    {
        var points = new (DateTime, double)[] { (At(D1, 1), 10), (At(D1, 23), 11), (At(D2, 5), 20), (At(D3, 2), 30) };

        SortedDictionary<DateOnly, double> closes = DailySeries.DailyCloses(points, endExclusive: D3);

        Assert.Equal(new[] { D1, D2 }, closes.Keys);
        Assert.Equal(11, closes[D1]);
        Assert.Equal(20, closes[D2]);
    }

    [Fact]
    public void Non_finite_points_are_ignored_never_turned_into_zero()
    {
        var points = new (DateTime, double)[] { (At(D1, 1), double.NaN), (At(D2, 1), 5) };

        SortedDictionary<DateOnly, double> closes = DailySeries.DailyCloses(points, D3);

        Assert.Equal(new[] { D2 }, closes.Keys);
    }

    [Fact]
    public void Unix_ms_pairs_skip_malformed_entries()
    {
        long ms = new DateTimeOffset(At(D1, 12)).ToUnixTimeMilliseconds();
        var pairs = new[] { new double[] { ms, 1.5 }, new double[] { ms }, new double[] { ms, double.NaN } };

        List<(DateTime AtUtc, double Value)> points = DailySeries.FromUnixMs(pairs).ToList();

        Assert.Single(points);
        Assert.Equal(At(D1, 12), points[0].AtUtc);
    }

    [Fact]
    public void Full_coverage_sums_every_token()
    {
        SortedDictionary<DateOnly, DailyAggregate> sum = DailySeries.Sum(new[]
        {
            Series((D1, 10), (D2, 10)),
            Series((D1, 5), (D2, 6)),
        });

        Assert.Equal(15, sum[D1].Sum);
        Assert.Equal(16, sum[D2].Sum);
        Assert.Equal(2, sum[D2].Count);
    }

    [Fact]
    public void A_day_with_a_missing_token_gets_no_point_rather_than_a_low_total()
    {
        // Token B exists on D1 and D3 but has no value on D2: coverage 50 % on D2.
        SortedDictionary<DateOnly, DailyAggregate> sum = DailySeries.Sum(new[]
        {
            Series((D1, 10), (D2, 10), (D3, 10)),
            Series((D1, 100), (D3, 100)),
        });

        Assert.Equal(new[] { D1, D3 }, sum.Keys);
        Assert.Equal(110, sum[D3].Sum);
    }

    [Fact]
    public void A_token_is_not_expected_before_it_exists()
    {
        // Token B appears on D2 (new listing): D1 is still complete.
        SortedDictionary<DateOnly, DailyAggregate> sum = DailySeries.Sum(new[]
        {
            Series((D1, 10), (D2, 10)),
            Series((D2, 5)),
        });

        Assert.Equal(10, sum[D1].Sum);
        Assert.Equal(1, sum[D1].Expected);
        Assert.Equal(15, sum[D2].Sum);
    }

    [Fact]
    public void An_explicit_expected_range_marks_missing_data_as_missing()
    {
        // Token B's fetch failed: no value at all, but expected on D1..D2 → both days dropped.
        var failed = new TokenDailySeries(new Dictionary<DateOnly, double>(), D1, D2);

        SortedDictionary<DateOnly, DailyAggregate> sum = DailySeries.Sum(new[] { Series((D1, 10), (D2, 10)), failed });

        Assert.Empty(sum);
    }

    [Fact]
    public void Coverage_threshold_is_inclusive()
    {
        // 9 of 10 tokens present = exactly 90 % → published.
        var tokens = new List<TokenDailySeries>();
        tokens.Add(Series((D1, 1), (D3, 1)));
        for (int i = 1; i < 10; i++)
        {
            tokens.Add(Series((D1, 1), (D2, 1), (D3, 1)));
        }

        SortedDictionary<DateOnly, DailyAggregate> sum = DailySeries.Sum(tokens);

        Assert.Equal(9, sum[D2].Count);
        Assert.Equal(10, sum[D2].Expected);
    }

    [Theory]
    [InlineData(100.0, 110.0, 0.1)]
    [InlineData(100.0, 90.0, -0.1)]
    public void Change_between_two_known_values(double from, double to, double expected)
    {
        Assert.Equal(expected, DailySeries.Change(from, to)!.Value, 10);
    }

    [Theory]
    [InlineData(null, 110.0)]
    [InlineData(100.0, null)]
    [InlineData(0.0, 110.0)]
    public void Change_is_unknown_when_an_end_is_missing(double? from, double? to)
    {
        Assert.Null(DailySeries.Change(from, to));
    }

    private static DateTime At(DateOnly day, int hour)
    {
        return day.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc);
    }

    private static TokenDailySeries Series(params (DateOnly Day, double Value)[] points)
    {
        return new TokenDailySeries(points.ToDictionary(p => p.Day, p => p.Value));
    }
}
