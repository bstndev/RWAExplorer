using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Web.Models;

/// <summary>
/// One KPI tile: a label, a formatted value, an optional line below and an optional link on the whole tile.
/// <paramref name="HintClass"/> adds a CSS class to the line below (a colour); <paramref name="HintHref"/> makes that
/// line a link, which only works on a tile without <paramref name="Href"/> (a link cannot contain a link).
/// </summary>
public sealed record KpiTileModel(string Label, string Value, string? Hint = null, string? Href = null, string? HintClass = null, string? HintHref = null);

/// <summary>Liquidity class badge; the reason, when known, gives the tooltip.</summary>
public sealed record LiquidityBadgeModel(LiquidityClass Class, LiquidityReason? Reason = null)
{
    public string Tooltip
    {
        get
        {
            if (Reason == null)
            {
                return LiquidityText.Definition(Class);
            }

            return LiquidityText.Describe(Reason.Value);
        }
    }
}

/// <summary>Message shown instead of an empty table or chart, with an optional way out.</summary>
public sealed record EmptyStateModel(string Message, string? LinkText = null, string? Href = null);

/// <summary>"Updated 12 min ago", or "Data as of …" once the data is older than <see cref="StaleAfter"/>.</summary>
public sealed record DataFreshness(DateTime? AsOfUtc, DateTime NowUtc)
{
    /// <summary>The market sync runs every hour: past 3 hours, the data is shown with its date rather than its age.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(3);

    public bool HasData
    {
        get { return AsOfUtc != null; }
    }

    public bool IsStale
    {
        get
        {
            if (AsOfUtc == null)
            {
                return true;
            }

            return NowUtc - AsOfUtc.Value > StaleAfter;
        }
    }

    public string Text
    {
        get
        {
            if (AsOfUtc == null)
            {
                return "No market data yet";
            }

            if (IsStale)
            {
                return "Data as of " + DisplayFormat.DateTimeUtc(AsOfUtc.Value);
            }

            return "Updated " + DisplayFormat.Relative(AsOfUtc.Value, NowUtc);
        }
    }
}
