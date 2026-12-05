using Microsoft.AspNetCore.Http;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;

namespace RwaExplorer.Web.Models;

/// <summary>
/// The lists hide tokens (and RWAs) without liquidity data by default: they are most of the catalog and say little.
/// <c>?nodata=true</c> shows them. Asking for the "no data" class explicitly always shows them.
/// </summary>
public static class NoDataVisibility
{
    public const string QueryKey = "nodata";

    /// <summary>True when the query string asks for the rows without liquidity data.</summary>
    public static bool IsShown(string? value)
    {
        if (value == null)
        {
            return false;
        }

        return string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The rows with liquidity data, and how many were left out.</summary>
    public static IReadOnlyList<TokenStateRow> Hide(IReadOnlyList<TokenStateRow> rows, out int hiddenCount)
    {
        var kept = new List<TokenStateRow>();
        foreach (TokenStateRow row in rows)
        {
            if (row.LiquidityClass != LiquidityClass.NoData)
            {
                kept.Add(row);
            }
        }

        hiddenCount = rows.Count - kept.Count;
        return kept;
    }

    /// <summary>The current page with the same filters, plus <c>nodata=true</c>.</summary>
    public static string ShowMoreUrl(HttpRequest request)
    {
        QueryString query = request.QueryString.Add(QueryKey, "true");
        return request.Path.Value + query.Value;
    }
}
