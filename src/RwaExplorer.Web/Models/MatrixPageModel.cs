using RwaExplorer.Core.Analytics;
using RwaExplorer.Web.Formatting;

namespace RwaExplorer.Web.Models;

/// <summary>One choice of a filter drop-down: the value sent in the query string and the text shown.</summary>
public sealed record MatrixFilterOption(string Value, string Label);

/// <summary>A headline sentence of the matrix page and the page or row it points to.</summary>
public sealed record MatrixInsight(string Text, string Href);

/// <summary>The RWA × issuer matrix page: the filtered matrix, the choices of its filters and its headline sentences.</summary>
/// <param name="ShowAll">True to show every row kept by the filter; otherwise only the <see cref="RowLimit"/> largest.</param>
/// <param name="Rows">Rows shown: the largest <see cref="RowLimit"/> of the matrix, or all of them.</param>
/// <param name="ColumnIndexes">Indexes (in <c>Matrix.Columns</c> and in each row's cells) of the columns that have
/// at least one token in <paramref name="Rows"/>: an issuer with no token in the rows shown gets no empty column.</param>
public sealed record MatrixPageModel(
    RwaIssuerMatrix Matrix,
    bool ShowAll,
    IReadOnlyList<MatrixRow> Rows,
    IReadOnlyList<int> ColumnIndexes,
    IReadOnlyList<MatrixFilterOption> AssetTypes,
    IReadOnlyList<MatrixFilterOption> Issuers,
    IReadOnlyList<MatrixInsight> Insights)
{
    /// <summary>
    /// Rows shown by default. The market has over a thousand RWAs on Solana, most of them tiny: the default view keeps
    /// the page light and readable, "show all" (or a link to a row further down) gives the rest.
    /// </summary>
    public const int RowLimit = 100;

    /// <summary>True when the database holds at least one Solana token with market data.</summary>
    public bool HasData
    {
        get { return Matrix.Facts.RwaCount > 0; }
    }

    public MatrixFilter Filter
    {
        get { return Matrix.Filter; }
    }

    public bool IsFiltered
    {
        get { return MatrixQuery.IsFiltered(Matrix.Filter); }
    }

    /// <summary>Rows kept by the filter but not shown (0 when everything is shown).</summary>
    public int HiddenRowCount
    {
        get { return Matrix.Rows.Count - Rows.Count; }
    }

    /// <summary>The same view with every row: the current filters plus "all=true".</summary>
    public string ShowAllUrl
    {
        get { return MatrixQuery.Url(Matrix.Filter, true); }
    }

    /// <summary>
    /// Builds the page from the latest state of every token. The filter choices and the headline sentences
    /// always cover the whole market, so a filter never hides the way back.
    /// </summary>
    public static MatrixPageModel Create(IReadOnlyList<TokenStateRow> tokens, MatrixFilter filter, bool showAll)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(filter);

        RwaIssuerMatrix all = MatrixBuilder.Build(tokens, MatrixFilter.None);
        RwaIssuerMatrix matrix = all;
        if (MatrixQuery.IsFiltered(filter))
        {
            matrix = MatrixBuilder.Build(tokens, filter);
        }

        List<MatrixRow> rows = matrix.Rows.ToList();
        if (!showAll && rows.Count > RowLimit)
        {
            rows = rows.Take(RowLimit).ToList();
        }

        var columnIndexes = new List<int>();
        for (int i = 0; i < matrix.Columns.Count; i++)
        {
            int column = i;
            if (rows.Any(r => r.Cells[column] != null))
            {
                columnIndexes.Add(column);
            }
        }

        return new MatrixPageModel(
            matrix,
            showAll,
            rows,
            columnIndexes,
            AssetTypeOptions(all),
            IssuerOptions(all),
            MatrixInsights.Build(all.Facts));
    }

    /// <summary>Asset types of the RWAs, most RWAs first, then by name: "Stocks (31)".</summary>
    public static IReadOnlyList<MatrixFilterOption> AssetTypeOptions(RwaIssuerMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        return matrix.Rows
            .Where(r => !string.IsNullOrWhiteSpace(r.AssetType))
            .GroupBy(r => r.AssetType!.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            .Select(g => new { Key = g.Key, Count = g.Count(), Label = DisplayFormat.AssetType(g.Key) })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Label, StringComparer.Ordinal)
            .Select(x => new MatrixFilterOption(x.Key, x.Label + " (" + DisplayFormat.Count(x.Count) + ")"))
            .ToList();
    }

    /// <summary>Issuers in the order of the matrix columns: "xStocks (42 RWAs)".</summary>
    public static IReadOnlyList<MatrixFilterOption> IssuerOptions(RwaIssuerMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var options = new List<MatrixFilterOption>();
        foreach (MatrixColumn column in matrix.Columns)
        {
            string unit = column.RwaCount == 1 ? " RWA)" : " RWAs)";
            options.Add(new MatrixFilterOption(column.IssuerId, column.IssuerName + " (" + DisplayFormat.Count(column.RwaCount) + unit));
        }

        return options;
    }
}

/// <summary>Reads the matrix filters from the query string and writes them back, so a filtered view can be shared.</summary>
public static class MatrixQuery
{
    public const string AssetTypeKey = "type";
    public const string IssuerKey = "issuer";
    public const string MultiIssuerKey = "multi";
    public const string ShowAllKey = "all";

    /// <summary>
    /// Blank values mean "no filter"; values are trimmed and the asset type lower-cased.
    /// The multi-issuer flag is read by <see cref="IsOn"/>.
    /// </summary>
    public static MatrixFilter ToFilter(string? assetType, string? issuerId, string? multiIssuerOnly)
    {
        string? type = null;
        if (!string.IsNullOrWhiteSpace(assetType))
        {
            type = assetType.Trim().ToLowerInvariant();
        }

        string? issuer = null;
        if (!string.IsNullOrWhiteSpace(issuerId))
        {
            issuer = issuerId.Trim();
        }

        return new MatrixFilter
        {
            AssetType = type,
            IssuerId = issuer,
            MultiIssuerOnly = IsOn(multiIssuerOnly),
        };
    }

    /// <summary>True for "true", "1" or "on" (an HTML checkbox), whatever the case; false otherwise.</summary>
    public static bool IsOn(string? flag)
    {
        if (string.IsNullOrWhiteSpace(flag))
        {
            return false;
        }

        string value = flag.Trim();
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || value == "1"
            || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFiltered(MatrixFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return !string.IsNullOrWhiteSpace(filter.AssetType)
            || !string.IsNullOrWhiteSpace(filter.IssuerId)
            || filter.MultiIssuerOnly;
    }

    /// <summary>"/matrix?type=stock&amp;issuer=xstocks&amp;multi=true", or "/matrix" without filter.</summary>
    public static string Url(MatrixFilter filter)
    {
        return Url(filter, false);
    }

    /// <summary>Same as <see cref="Url(MatrixFilter)"/>, with "all=true" when every row is to be shown.</summary>
    public static string Url(MatrixFilter filter, bool showAll)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(filter.AssetType))
        {
            parts.Add(AssetTypeKey + "=" + Uri.EscapeDataString(filter.AssetType));
        }

        if (!string.IsNullOrWhiteSpace(filter.IssuerId))
        {
            parts.Add(IssuerKey + "=" + Uri.EscapeDataString(filter.IssuerId));
        }

        if (filter.MultiIssuerOnly)
        {
            parts.Add(MultiIssuerKey + "=true");
        }

        if (showAll)
        {
            parts.Add(ShowAllKey + "=true");
        }

        if (parts.Count == 0)
        {
            return "/matrix";
        }

        return "/matrix?" + string.Join("&", parts);
    }
}
