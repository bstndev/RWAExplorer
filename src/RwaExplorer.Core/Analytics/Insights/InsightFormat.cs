using System.Globalization;

namespace RwaExplorer.Core.Analytics.Insights;

/// <summary>Number formatting of the insight sentences. Invariant culture, so a report reads the same everywhere.</summary>
public static class InsightFormat
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Compact USD amount: $1.2B, $1.2M, $850k, $1.5k, $950.</summary>
    public static string Money(double usd)
    {
        string sign = "";
        if (usd < 0)
        {
            sign = "-";
        }

        double abs = Math.Abs(usd);

        // Thresholds account for rounding, so 999,999 prints as $1M, not $1000k.
        if (abs >= 999_950_000)
        {
            return sign + "$" + (abs / 1_000_000_000).ToString("0.#", Invariant) + "B";
        }

        if (abs >= 999_500)
        {
            return sign + "$" + (abs / 1_000_000).ToString("0.#", Invariant) + "M";
        }

        if (abs >= 9_999.5)
        {
            return sign + "$" + (abs / 1_000).ToString("0", Invariant) + "k";
        }

        if (abs >= 999.5)
        {
            return sign + "$" + (abs / 1_000).ToString("0.#", Invariant) + "k";
        }

        return sign + "$" + abs.ToString("0", Invariant);
    }

    /// <summary>Unit price: 2 decimals from $1 ($180.25), up to 6 below ($0.004213).</summary>
    public static string Price(double usd)
    {
        if (Math.Abs(usd) >= 1)
        {
            return "$" + usd.ToString("#,0.00", Invariant);
        }

        return "$" + usd.ToString("0.######", Invariant);
    }

    /// <summary>Percentage with 1 decimal: 12.3%. The input is in percent (12.3, not 0.123).</summary>
    public static string Percent(double percent)
    {
        return percent.ToString("0.0", Invariant) + "%";
    }

    /// <summary>Percentage with its sign: +12.3%, -4.0%, 0.0%.</summary>
    public static string SignedPercent(double percent)
    {
        string text = Percent(percent);
        if (text != "0.0%" && percent > 0)
        {
            return "+" + text;
        }

        if (text == "-0.0%")
        {
            return "0.0%";
        }

        return text;
    }

    /// <summary>"1 token", "3 tokens".</summary>
    public static string Count(int count, string singular, string plural)
    {
        if (count == 1)
        {
            return "1 " + singular;
        }

        return count.ToString(Invariant) + " " + plural;
    }

    /// <summary>"A, B, C and 2 more" (at most <paramref name="max"/> names).</summary>
    public static string List(IReadOnlyList<string> names, int max)
    {
        ArgumentNullException.ThrowIfNull(names);
        int shown = Math.Max(1, Math.Min(max, names.Count));
        string text = string.Join(", ", names.Take(shown));
        if (names.Count > shown)
        {
            text += " and " + (names.Count - shown).ToString(Invariant) + " more";
        }

        return text;
    }
}
