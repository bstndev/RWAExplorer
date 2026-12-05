using RwaExplorer.Core.Domain;

namespace RwaExplorer.Core.Analytics;

/// <summary>
/// Filters of the token list. A null or blank value means "no filter". Every filter is an exact match on an id,
/// except <see cref="Query"/>, a case-insensitive search in the token, RWA and issuer names, symbols and mint.
/// </summary>
public sealed record TokenListFilter
{
    public static TokenListFilter None { get; } = new TokenListFilter();

    /// <summary>CoinGecko RWA id.</summary>
    public string? RwaId { get; init; }

    /// <summary>
    /// Issuer ids (a token matches any of them); <see cref="MarketAggregator.UnknownKey"/> stands for the tokens
    /// without a known issuer. Empty means no filter.
    /// </summary>
    public IReadOnlyList<string> IssuerIds { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Asset types of the RWA (stock, etf…; a token matches any of them), or <see cref="MarketAggregator.UnknownKey"/>
    /// when not known. Empty means no filter.
    /// </summary>
    public IReadOnlyList<string> AssetTypes { get; init; } = Array.Empty<string>();

    /// <summary>Liquidity classes kept (a token matches any of them). Empty means no filter.</summary>
    public IReadOnlyList<LiquidityClass> LiquidityClasses { get; init; } = Array.Empty<LiquidityClass>();

    public string? Query { get; init; }

    public bool IsEmpty
    {
        get
        {
            return string.IsNullOrWhiteSpace(RwaId)
                && IssuerIds.Count == 0
                && AssetTypes.Count == 0
                && LiquidityClasses.Count == 0
                && string.IsNullOrWhiteSpace(Query);
        }
    }
}

/// <summary>Filtering and ordering of the token list, and the small statistics of the list and detail pages. Pure.</summary>
public static class TokenCatalog
{
    /// <summary>
    /// The rows kept by <paramref name="filter"/>, largest verified value first (unknown values last), then largest
    /// liquidity (unknown last), then by token id: equal inputs always give the same order.
    /// </summary>
    public static IReadOnlyList<TokenStateRow> Filter(IEnumerable<TokenStateRow> rows, TokenListFilter filter)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(filter);

        IEnumerable<TokenStateRow> kept = rows;
        if (!string.IsNullOrWhiteSpace(filter.RwaId))
        {
            string rwaId = filter.RwaId.Trim();
            kept = kept.Where(r => string.Equals(r.RwaId, rwaId, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.IssuerIds.Count > 0)
        {
            kept = kept.Where(r => ContainsKey(filter.IssuerIds, KeyOrUnknown(r.IssuerId)));
        }

        if (filter.AssetTypes.Count > 0)
        {
            kept = kept.Where(r => ContainsKey(filter.AssetTypes, KeyOrUnknown(r.AssetType)));
        }

        if (filter.LiquidityClasses.Count > 0)
        {
            kept = kept.Where(r => filter.LiquidityClasses.Contains(r.LiquidityClass));
        }

        if (!string.IsNullOrWhiteSpace(filter.Query))
        {
            string query = filter.Query.Trim();
            kept = kept.Where(r => Matches(r, query));
        }

        return kept
            .OrderBy(r => r.TrustedValueUsd == null ? 1 : 0)
            .ThenByDescending(r => r.TrustedValueUsd ?? 0)
            .ThenBy(r => r.UsableLiquidityUsd == null ? 1 : 0)
            .ThenByDescending(r => r.UsableLiquidityUsd ?? 0)
            .ThenBy(r => r.TokenId)
            .ToList();
    }

    private static bool ContainsKey(IReadOnlyList<string> keys, string key)
    {
        foreach (string wanted in keys)
        {
            if (string.Equals(wanted.Trim(), key, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Parses a liquidity class from a query string value ("tradable", "thin", "illiquid", "nodata"); null otherwise.</summary>
    public static LiquidityClass? ParseClass(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string key = value.Trim().ToLowerInvariant();
        if (key == "tradable")
        {
            return LiquidityClass.Tradable;
        }

        if (key == "thin")
        {
            return LiquidityClass.Thin;
        }

        if (key == "illiquid")
        {
            return LiquidityClass.Illiquid;
        }

        if (key == "nodata" || key == "no-data")
        {
            return LiquidityClass.NoData;
        }

        return null;
    }

    /// <summary>Parses several query string values; unknown values are skipped, duplicates kept once.</summary>
    public static List<LiquidityClass> ParseClasses(IEnumerable<string?>? values)
    {
        var parsed = new List<LiquidityClass>();
        if (values == null)
        {
            return parsed;
        }

        foreach (string? value in values)
        {
            LiquidityClass? liquidityClass = ParseClass(value);
            if (liquidityClass != null && !parsed.Contains(liquidityClass.Value))
            {
                parsed.Add(liquidityClass.Value);
            }
        }

        return parsed;
    }

    /// <summary>The query string value of a liquidity class (inverse of <see cref="ParseClass"/>).</summary>
    public static string ClassKey(LiquidityClass liquidityClass)
    {
        switch (liquidityClass)
        {
            case LiquidityClass.Tradable:
                return "tradable";
            case LiquidityClass.Thin:
                return "thin";
            case LiquidityClass.Illiquid:
                return "illiquid";
            default:
                return "nodata";
        }
    }

    /// <summary>Median of the usable (finite) values; null when there is none. Missing values are skipped, never read as 0.</summary>
    public static double? Median(IEnumerable<double?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        List<double> known = values
            .Where(v => v != null && double.IsFinite(v.Value))
            .Select(v => v!.Value)
            .OrderBy(v => v)
            .ToList();
        if (known.Count == 0)
        {
            return null;
        }

        int middle = known.Count / 2;
        if (known.Count % 2 == 1)
        {
            return known[middle];
        }

        return (known[middle - 1] + known[middle]) / 2;
    }

    /// <summary>(price − median) / median: 0.012 means 1.2 % above the median. Null when either side is unknown or the median is not positive.</summary>
    public static double? DeviationFromMedian(double? price, double? median)
    {
        double? p = Numbers.Positive(price);
        double? m = Numbers.Positive(median);
        if (p == null || m == null)
        {
            return null;
        }

        return (p.Value - m.Value) / m.Value;
    }

    /// <summary>
    /// The versions of one RWA compared with each other: the median of their prices, and each version's deviation
    /// from it. With a single priced version the deviation is 0; versions without a price get a null deviation.
    /// </summary>
    public static RwaVersionComparison CompareVersions(IEnumerable<TokenStateRow> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        List<TokenStateRow> ordered = Filter(versions, TokenListFilter.None).ToList();
        double? median = Median(ordered.Select(v => v.PriceUsd));

        var items = new List<RwaVersion>();
        foreach (TokenStateRow version in ordered)
        {
            items.Add(new RwaVersion(version, DeviationFromMedian(version.PriceUsd, median)));
        }

        return new RwaVersionComparison(median, items);
    }

    /// <summary>
    /// 24-hour change of a group of tokens: the median of their coins' 24-hour price changes, in percent.
    /// Versions of one RWA track the same underlying, so the median resists one badly quoted version.
    /// </summary>
    public static double? MedianChange24hPct(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Median(rows.Select(r => Numbers.Finite(r.PriceChange24hPct)));
    }

    /// <summary>Best liquidity class among the rows: Tradable, then Thin, then Illiquid, then NoData.</summary>
    public static LiquidityClass BestClass(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        LiquidityClass best = LiquidityClass.NoData;
        foreach (TokenStateRow row in rows)
        {
            if (Rank(row.LiquidityClass) > Rank(best))
            {
                best = row.LiquidityClass;
            }
        }

        return best;
    }

    /// <summary>Number of tokens by value status: why some tokens are left out of the totals.</summary>
    public static ValueCoverage Coverage(IEnumerable<TokenStateRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        int verified = 0;
        int unverified = 0;
        int noData = 0;
        foreach (TokenStateRow row in rows)
        {
            if (row.TrustedValueUsd != null)
            {
                verified++;
            }
            else if (row.ValueStatus == ValueStatus.Unverified)
            {
                unverified++;
            }
            else
            {
                noData++;
            }
        }

        return new ValueCoverage(verified, unverified, noData);
    }

    private static int Rank(LiquidityClass liquidityClass)
    {
        switch (liquidityClass)
        {
            case LiquidityClass.Tradable:
                return 3;
            case LiquidityClass.Thin:
                return 2;
            case LiquidityClass.Illiquid:
                return 1;
            default:
                return 0;
        }
    }

    private static bool Matches(TokenStateRow row, string query)
    {
        string?[] fields = new[] { row.Symbol, row.Name, row.RwaName, row.RwaSymbol, row.RwaId, row.IssuerName, row.IssuerId, row.Mint };
        foreach (string? field in fields)
        {
            if (field != null && field.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string KeyOrUnknown(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return MarketAggregator.UnknownKey;
        }

        return key;
    }
}

/// <summary>One Solana version of an RWA, with its price deviation from the median of the versions.</summary>
/// <param name="DeviationVsMedian">(price − median) / median; null when the version has no price.</param>
public sealed record RwaVersion(TokenStateRow Token, double? DeviationVsMedian);

/// <param name="MedianPriceUsd">Median price of the priced versions; null when none has a price.</param>
/// <param name="Versions">Largest verified value first (same order as the token list).</param>
public sealed record RwaVersionComparison(double? MedianPriceUsd, IReadOnlyList<RwaVersion> Versions);

/// <summary>How many tokens have a verified value, an unverified one (no global market cap to check it) or none.</summary>
public readonly record struct ValueCoverage(int Verified, int Unverified, int NoData)
{
    public int Total
    {
        get { return Verified + Unverified + NoData; }
    }

    /// <summary>Tokens left out of the value totals.</summary>
    public int Excluded
    {
        get { return Unverified + NoData; }
    }
}

/// <summary>One point of a token's history: its price and verified value at one sync pass. Missing numbers stay null.</summary>
public readonly record struct TokenHistoryPoint(DateTime AtUtc, double? PriceUsd, double? ValueUsd)
{
    /// <summary>Builds a point with the same rules as <see cref="TokenStateRow"/>: reference price first, verified value only.</summary>
    public static TokenHistoryPoint From(
        DateTime atUtc, double? referencePriceUsd, double? onchainPriceUsd, double? solanaValueUsd, ValueStatus status)
    {
        double? price = Numbers.Positive(referencePriceUsd);
        if (price == null)
        {
            price = Numbers.Positive(onchainPriceUsd);
        }

        double? value = null;
        if (status.CountsInTotals())
        {
            value = Numbers.NonNegative(solanaValueUsd);
        }

        return new TokenHistoryPoint(atUtc, price, value);
    }

    /// <summary>
    /// At most <paramref name="max"/> points, evenly spread, always keeping the first and the last. Points are
    /// only dropped, never moved or invented. Input must be sorted by time.
    /// </summary>
    public static IReadOnlyList<TokenHistoryPoint> Thin(IReadOnlyList<TokenHistoryPoint> points, int max)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 2);
        if (points.Count <= max)
        {
            return points;
        }

        var kept = new List<TokenHistoryPoint>(max);
        double step = (double)(points.Count - 1) / (max - 1);
        int previous = -1;
        for (int i = 0; i < max; i++)
        {
            int index = (int)Math.Round(i * step, MidpointRounding.AwayFromZero);
            if (index > points.Count - 1)
            {
                index = points.Count - 1;
            }

            if (index != previous)
            {
                kept.Add(points[index]);
                previous = index;
            }
        }

        return kept;
    }
}
