using System.Globalization;

namespace RwaExplorer.Web.Pulse;

/// <summary>
/// Links and texts used to share the daily read. A shared link names its day (<c>/?d=2026-12-05</c>): X and
/// Telegram cache a link's preview, so a link per day gets a fresh card every day.
/// </summary>
public static class PulseLinks
{
    /// <summary>Query string key of the shared day on the dashboard.</summary>
    public const string DayKey = "d";

    /// <summary>Longest share text before the link, so the post stays well under X's limit.</summary>
    public const int MaxShareTextLength = 200;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>"2026-12-05".</summary>
    public static string Iso(DateOnly day)
    {
        return day.ToString("yyyy-MM-dd", Invariant);
    }

    /// <summary>"5 Dec 2026".</summary>
    public static string DisplayDate(DateOnly day)
    {
        return day.ToString("d MMM yyyy", Invariant);
    }

    /// <summary>Reads a day written as "yyyy-MM-dd"; false for anything else.</summary>
    public static bool TryParseDay(string? value, out DateOnly day)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            day = default;
            return false;
        }

        return DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", Invariant, DateTimeStyles.None, out day);
    }

    /// <summary>"/?d=2026-12-05": the dashboard, with the share card of that day in its preview tags.</summary>
    public static string SharePath(DateOnly day)
    {
        return "/?" + DayKey + "=" + Iso(day);
    }

    /// <summary>"/og/2026-12-05.png": the 1200×630 share image of that day.</summary>
    public static string ImagePath(DateOnly day)
    {
        return "/og/" + Iso(day) + ".png";
    }

    /// <summary>"solana-rwa-pulse-2026-12-05.png".</summary>
    public static string ImageFileName(DateOnly day)
    {
        return "solana-rwa-pulse-" + Iso(day) + ".png";
    }

    /// <summary>Post text: the title and the first notable fact, shortened to <see cref="MaxShareTextLength"/>.</summary>
    public static string ShareText(PulseDay pulse)
    {
        ArgumentNullException.ThrowIfNull(pulse);
        string text = pulse.Title + ": the Solana RWA market in one card.";
        if (pulse.Insights.Count > 0)
        {
            text = pulse.Title + ". " + pulse.Insights[0].Headline;
        }

        if (text.Length > MaxShareTextLength)
        {
            text = text.Substring(0, MaxShareTextLength - 1).TrimEnd() + "…";
        }

        return text;
    }

    /// <summary>X "post" intent with the text and the link filled in.</summary>
    public static string XIntentUrl(string text, string url)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(url);
        return "https://x.com/intent/post?text=" + Uri.EscapeDataString(text) + "&url=" + Uri.EscapeDataString(url);
    }
}
