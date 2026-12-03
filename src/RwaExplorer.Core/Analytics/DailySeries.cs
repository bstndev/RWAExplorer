namespace RwaExplorer.Core.Analytics;

/// <summary>Keys of the daily series stored in DailyMetric (dashboard tiles, Pulse).</summary>
public static class MetricKeys
{
    public const string SolanaValue = "solana.value";
    public const string SolanaLiquidity = "solana.liquidity";
    public const string SolanaTokens = "solana.tokens";
    public const string SolanaRwas = "solana.rwas";
    public const string SolanaIssuers = "solana.issuers";
}

/// <summary>One token's daily values, with the day range over which a value is expected.</summary>
/// <param name="Values">Actual values only — a missing day is simply absent (never 0).</param>
/// <param name="ExpectedFrom">First day a value is expected. Defaults to the first day with a value.</param>
/// <param name="ExpectedTo">Last day a value is expected. Defaults to the last day with a value.</param>
public sealed record TokenDailySeries(
    IReadOnlyDictionary<DateOnly, double> Values,
    DateOnly? ExpectedFrom = null,
    DateOnly? ExpectedTo = null)
{
    public DateOnly? From
    {
        get
        {
            if (ExpectedFrom != null)
            {
                return ExpectedFrom;
            }

            if (Values.Count == 0)
            {
                return null;
            }

            return Values.Keys.Min();
        }
    }

    public DateOnly? To
    {
        get
        {
            if (ExpectedTo != null)
            {
                return ExpectedTo;
            }

            if (Values.Count == 0)
            {
                return null;
            }

            return Values.Keys.Max();
        }
    }
}

/// <param name="Sum">Sum of the values actually present that day.</param>
/// <param name="Count">Number of tokens with a value that day.</param>
/// <param name="Expected">Number of tokens expected to have a value that day.</param>
public readonly record struct DailyAggregate(double Sum, int Count, int Expected)
{
    public double Coverage
    {
        get
        {
            if (Expected == 0)
            {
                return 0;
            }

            return (double)Count / Expected;
        }
    }
}

/// <summary>
/// Daily aggregation with a strict "no extrapolation" policy:
/// <list type="bullet">
/// <item>a missing value is never replaced (no 0, no carry-forward of the last known value, no interpolation);</item>
/// <item>a day whose coverage is too low (some tokens expected that day have no value) produces <b>no point</b>,
/// rather than an artificially low total;</item>
/// <item>a change between two dates is unknown (null) if either end is missing.</item>
/// </list>
/// </summary>
public static class DailySeries
{
    /// <summary>Minimum share of expected tokens that must have a value for a day to be published.</summary>
    public const double DefaultMinCoverage = 0.9;

    /// <summary>
    /// Last value of each UTC day ("daily close"), for days strictly before <paramref name="endExclusive"/>
    /// (pass today: the current day is incomplete).
    /// </summary>
    public static SortedDictionary<DateOnly, double> DailyCloses(IEnumerable<(DateTime AtUtc, double Value)> points, DateOnly endExclusive)
    {
        ArgumentNullException.ThrowIfNull(points);

        var closes = new SortedDictionary<DateOnly, (DateTime At, double Value)>();
        foreach ((DateTime at, double value) in points)
        {
            if (!double.IsFinite(value))
            {
                continue;
            }

            DateOnly day = DateOnly.FromDateTime(at);
            if (day >= endExclusive)
            {
                continue;
            }

            // Keep the latest point of the day.
            bool hasCurrent = closes.TryGetValue(day, out (DateTime At, double Value) current);
            if (!hasCurrent || at >= current.At)
            {
                closes[day] = (at, value);
            }
        }

        return new SortedDictionary<DateOnly, double>(closes.ToDictionary(kv => kv.Key, kv => kv.Value.Value));
    }

    /// <summary>Converts CoinGecko [unix ms, value] pairs to (UTC time, value); malformed pairs are skipped.</summary>
    public static IEnumerable<(DateTime AtUtc, double Value)> FromUnixMs(IEnumerable<double[]>? pairs)
    {
        if (pairs == null)
        {
            return Enumerable.Empty<(DateTime AtUtc, double Value)>();
        }

        return pairs
            .Where(p => p != null && p.Length >= 2 && double.IsFinite(p[0]) && double.IsFinite(p[1]))
            .Select(p => (DateTimeOffset.FromUnixTimeMilliseconds((long)p[0]).UtcDateTime, p[1]));
    }

    /// <summary>
    /// Sums token series per day. Only days with coverage ≥ <paramref name="minCoverage"/> are returned:
    /// other days are absent from the result (no point), never zero.
    /// </summary>
    public static SortedDictionary<DateOnly, DailyAggregate> Sum(
        IEnumerable<TokenDailySeries> tokens, double minCoverage = DefaultMinCoverage)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        List<TokenDailySeries> list = tokens.Where(t => t.From != null && t.To != null).ToList();
        IEnumerable<DateOnly> days = list.SelectMany(t => t.Values.Keys).Distinct();
        var result = new SortedDictionary<DateOnly, DailyAggregate>();

        foreach (DateOnly day in days)
        {
            double sum = 0;
            int count = 0;
            int expected = 0;
            foreach (TokenDailySeries token in list)
            {
                if (day < token.From!.Value || day > token.To!.Value)
                {
                    continue;
                }

                expected++;
                if (token.Values.TryGetValue(day, out double value))
                {
                    sum += value;
                    count++;
                }
            }

            var aggregate = new DailyAggregate(sum, count, expected);
            if (count > 0 && aggregate.Coverage >= minCoverage)
            {
                result[day] = aggregate;
            }
        }

        return result;
    }

    /// <summary>Relative change from <paramref name="from"/> to <paramref name="to"/>; null ("n/a") if either is missing or the base is not positive.</summary>
    public static double? Change(double? from, double? to)
    {
        if (from == null || to == null)
        {
            return null;
        }

        if (double.IsNaN(from.Value) || from.Value <= 0 || !double.IsFinite(to.Value))
        {
            return null;
        }

        return (to.Value - from.Value) / from.Value;
    }
}
