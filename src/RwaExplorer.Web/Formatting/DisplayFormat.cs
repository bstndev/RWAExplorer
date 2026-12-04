using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using RwaExplorer.Core.Analytics;

namespace RwaExplorer.Web.Formatting;

/// <summary>
/// Turns numbers and dates into the short texts shown by the pages. Pure and culture-independent.
/// A missing, NaN or infinite number is always shown as <see cref="NotAvailable"/>, never as 0:
/// the site never shows a value it does not have.
/// </summary>
public static class DisplayFormat
{
    public const string NotAvailable = "n/a";

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly string[] Suffixes = new[] { "", "k", "M", "B", "T" };

    /// <summary>US dollars, compact: "$873.2M", "$51.4k", "$12.34", "$0.42", "&lt;$0.01".</summary>
    public static string Usd(double? value)
    {
        return Dollars(value, 1);
    }

    /// <summary>US dollars, compact and without decimals above $1,000: "$50k", "$5k", "$2M" (thresholds, texts).</summary>
    public static string UsdRound(double? value)
    {
        return Dollars(value, 0);
    }

    /// <summary>A fraction as a percentage: 0.044 → "4.4%", 0.0004 → "0.04%".</summary>
    public static string Ratio(double? fraction)
    {
        if (!IsUsable(fraction))
        {
            return NotAvailable;
        }

        double percent = fraction.Value * 100;
        if (percent != 0 && Math.Abs(percent) < 1)
        {
            return percent.ToString("0.00", Invariant) + "%";
        }

        return percent.ToString("0.0", Invariant) + "%";
    }

    /// <summary>A change already expressed in percent, with its sign: 3.24 → "+3.2%", -1.5 → "-1.5%".</summary>
    public static string Change(double? percent)
    {
        if (!IsUsable(percent))
        {
            return NotAvailable;
        }

        double rounded = Math.Round(percent.Value, 1, MidpointRounding.AwayFromZero);
        if (rounded > 0)
        {
            return "+" + rounded.ToString("0.0", Invariant) + "%";
        }

        if (rounded < 0)
        {
            return rounded.ToString("0.0", Invariant) + "%";
        }

        return "0.0%";
    }

    /// <summary>A count with thousands separators: 1436 → "1,436".</summary>
    public static string Count(int value)
    {
        return value.ToString("#,0", Invariant);
    }

    /// <summary>How long ago a UTC time was: "just now", "12 min ago", "3 h ago", "2 days ago".</summary>
    public static string Relative(DateTime atUtc, DateTime nowUtc)
    {
        TimeSpan age = nowUtc - atUtc;
        if (age.TotalMinutes < 1)
        {
            return "just now";
        }

        if (age.TotalHours < 1)
        {
            return ((int)age.TotalMinutes).ToString(Invariant) + " min ago";
        }

        if (age.TotalDays < 1)
        {
            return ((int)age.TotalHours).ToString(Invariant) + " h ago";
        }

        int days = (int)age.TotalDays;
        if (days == 1)
        {
            return "1 day ago";
        }

        return days.ToString(Invariant) + " days ago";
    }

    /// <summary>A UTC time, spelled out: "4 Dec 2026, 14:00 UTC".</summary>
    public static string DateTimeUtc(DateTime atUtc)
    {
        return atUtc.ToString("d MMM yyyy, HH:mm", Invariant) + " UTC";
    }

    /// <summary>ISO 8601 UTC time for <c>&lt;time datetime&gt;</c> and scripts: "2026-12-04T14:00:00Z".</summary>
    public static string IsoUtc(DateTime atUtc)
    {
        return DateTime.SpecifyKind(atUtc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ssZ", Invariant);
    }

    /// <summary>A number for a <c>data-value</c> attribute (sorting in the browser); empty when unusable.</summary>
    public static string Raw(double? value)
    {
        if (!IsUsable(value))
        {
            return "";
        }

        return value.Value.ToString("R", Invariant);
    }

    /// <summary>Display name of a CoinGecko asset type: "stock" → "Stocks", missing → "Other".</summary>
    public static string AssetType(string? assetType)
    {
        if (string.IsNullOrWhiteSpace(assetType) || assetType == MarketAggregator.UnknownKey)
        {
            return "Other";
        }

        string key = assetType.Trim().ToLowerInvariant();
        if (key == "stock")
        {
            return "Stocks";
        }

        if (key == "etf")
        {
            return "ETFs";
        }

        if (key == "commodity")
        {
            return "Commodities";
        }

        return char.ToUpperInvariant(key[0]) + key.Substring(1).Replace('_', ' ');
    }

    private static string Dollars(double? value, int decimals)
    {
        if (!IsUsable(value))
        {
            return NotAvailable;
        }

        double amount = value.Value;
        string sign = amount < 0 ? "-" : "";
        double abs = Math.Abs(amount);

        if (abs == 0)
        {
            return "$0";
        }

        if (abs < 0.01)
        {
            return sign + "<$0.01";
        }

        if (abs < 1000)
        {
            string format = abs < 100 ? "0.00" : "0";
            return sign + "$" + abs.ToString(format, Invariant);
        }

        // Pick the unit after rounding, so 999,960 becomes "$1.0M" rather than "$1000.0k".
        int unit = 0;
        double scaled = abs;
        while (unit < Suffixes.Length - 1 && Math.Round(scaled, decimals, MidpointRounding.AwayFromZero) >= 1000)
        {
            scaled = scaled / 1000;
            unit++;
        }

        string pattern = decimals == 0 ? "0" : "0." + new string('0', decimals);
        return sign + "$" + scaled.ToString(pattern, Invariant) + Suffixes[unit];
    }

    private static bool IsUsable([NotNullWhen(true)] double? value)
    {
        return value != null && double.IsFinite(value.Value);
    }
}
