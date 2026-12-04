using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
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
/// <param name="Query">The filter read from the URL. <c>Matrix.Filter</c> is the filter applied: the same, except that
/// without any issuer in the URL it compares the default issuers (see <see cref="DefaultIssuerMinRwas"/>).</param>
/// <param name="UsesDefaultIssuers">True when the URL names no issuer and the default issuers are applied.</param>
/// <param name="AllIssuersUrl">The same view with every issuer ticked.</param>
/// <param name="IssuerSummary">Text of the closed issuer picker: "All issuers", the issuer's name, or "3 issuers".</param>
public sealed record MatrixPageModel(
    RwaIssuerMatrix Matrix,
    MatrixFilter Query,
    bool UsesDefaultIssuers,
    string AllIssuersUrl,
    bool ShowAll,
    IReadOnlyList<MatrixRow> Rows,
    IReadOnlyList<int> ColumnIndexes,
    IReadOnlyList<MatrixFilterOption> AssetTypes,
    IReadOnlyList<MatrixFilterOption> Issuers,
    string IssuerSummary,
    IReadOnlyList<MatrixInsight> Insights)
{
    /// <summary>
    /// Rows shown by default. The market has over a thousand RWAs on Solana, most of them tiny: the default view keeps
    /// the page light and readable, "show all" (or a link to a row further down) gives the rest.
    /// </summary>
    public const int RowLimit = 100;

    /// <summary>
    /// Without any issuer in the URL, the matrix compares the issuers with at least this many RWAs on Solana:
    /// the long tail of one-RWA issuers would add mostly empty columns. Tokens without a known issuer are left out.
    /// When no issuer reaches it, every issuer is shown.
    /// </summary>
    public const int DefaultIssuerMinRwas = 4;

    /// <summary>True when the database holds at least one Solana token with market data.</summary>
    public bool HasData
    {
        get { return Matrix.Facts.RwaCount > 0; }
    }

    public MatrixFilter Filter
    {
        get { return Matrix.Filter; }
    }

    /// <summary>True when the URL sets a filter (the default issuers alone do not count).</summary>
    public bool IsFiltered
    {
        get { return MatrixQuery.IsFiltered(Query); }
    }

    /// <summary>Rows kept by the filter but not shown (0 when everything is shown).</summary>
    public int HiddenRowCount
    {
        get { return Matrix.Rows.Count - Rows.Count; }
    }

    /// <summary>The same view with every row: the current filters plus "all=true".</summary>
    public string ShowAllUrl
    {
        get { return MatrixQuery.Url(Query, true); }
    }

    /// <summary>The same view with the default issuers: the current filters without any issuer.</summary>
    public string DefaultIssuersUrl
    {
        get { return MatrixQuery.Url(Query with { IssuerIds = Array.Empty<string>() }, ShowAll); }
    }

    /// <summary>True when the filter compares this issuer.</summary>
    public bool IsIssuerSelected(string issuerId)
    {
        return Matrix.Filter.SelectedIssuers().Contains(issuerId, StringComparer.Ordinal);
    }

    /// <summary>True when the liquidity filter has this class selected (false for every class when it is off).</summary>
    public bool IsLiquiditySelected(LiquidityClass liquidityClass)
    {
        return Matrix.Filter.FiltersLiquidity && Matrix.Filter.MatchesLiquidity(liquidityClass);
    }

    /// <summary>True when the cell is greyed out: the liquidity filter is on and the cell's class is not selected.</summary>
    public bool IsDimmed(MatrixCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return !Matrix.Filter.MatchesLiquidity(cell.LiquidityClass);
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

        MatrixFilter applied = filter;
        bool usesDefaultIssuers = false;
        if (filter.SelectedIssuers().Count == 0)
        {
            IReadOnlyList<string> defaults = DefaultIssuers(all);
            if (defaults.Count > 0)
            {
                applied = filter with { IssuerIds = defaults };
                usesDefaultIssuers = true;
            }
        }

        RwaIssuerMatrix matrix = all;
        if (MatrixQuery.IsFiltered(applied))
        {
            matrix = MatrixBuilder.Build(tokens, applied);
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

        MatrixFilter everyIssuer = filter with { IssuerIds = all.Columns.Select(c => c.IssuerId).ToList() };

        return new MatrixPageModel(
            matrix,
            filter,
            usesDefaultIssuers,
            MatrixQuery.Url(everyIssuer, showAll),
            showAll,
            rows,
            columnIndexes,
            AssetTypeOptions(all),
            IssuerOptions(all),
            IssuerSummaryText(all, applied, usesDefaultIssuers),
            MatrixInsights.Build(all.Facts));
    }

    /// <summary>Known issuers with at least <see cref="DefaultIssuerMinRwas"/> RWAs, in the order of the columns.</summary>
    public static IReadOnlyList<string> DefaultIssuers(RwaIssuerMatrix all)
    {
        ArgumentNullException.ThrowIfNull(all);
        return all.Columns
            .Where(c => c.IssuerId != MarketAggregator.UnknownKey && c.RwaCount >= DefaultIssuerMinRwas)
            .Select(c => c.IssuerId)
            .ToList();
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

    /// <summary>
    /// "Main issuers (5)" for the default selection, "All issuers" without selection or with every issuer ticked,
    /// the issuer's name for one, "3 issuers" for several.
    /// </summary>
    public static string IssuerSummaryText(RwaIssuerMatrix all, MatrixFilter filter, bool usesDefaultIssuers)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(filter);
        IReadOnlyList<string> selected = filter.SelectedIssuers();
        if (usesDefaultIssuers)
        {
            return "Main issuers (" + DisplayFormat.Count(selected.Count) + ")";
        }

        if (selected.Count == 0 || all.Columns.All(c => selected.Contains(c.IssuerId, StringComparer.Ordinal)))
        {
            return "All issuers";
        }

        if (selected.Count == 1)
        {
            MatrixColumn? column = all.Columns.FirstOrDefault(c => c.IssuerId == selected[0]);
            if (column != null)
            {
                return column.IssuerName;
            }

            return selected[0];
        }

        return DisplayFormat.Count(selected.Count) + " issuers";
    }
}

/// <summary>Reads the matrix filters from the query string and writes them back, so a filtered view can be shared.</summary>
public static class MatrixQuery
{
    public const string AssetTypeKey = "type";
    public const string IssuerKey = "issuer";
    public const string MultiIssuerKey = "multi";
    public const string LiquidityKey = "liq";
    public const string ShowAllKey = "all";

    /// <summary>Liquidity classes in the order of the legend, which is also their order in the URL.</summary>
    public static IReadOnlyList<LiquidityClass> LiquidityClasses { get; } = new[]
    {
        LiquidityClass.Tradable, LiquidityClass.Thin, LiquidityClass.Illiquid, LiquidityClass.NoData,
    };

    /// <summary>Without issuers nor liquidity classes: see <see cref="ToFilter(string?, IEnumerable{string?}?, string?, IEnumerable{string?}?)"/>.</summary>
    public static MatrixFilter ToFilter(string? assetType, string? issuerId, string? multiIssuerOnly)
    {
        return ToFilter(assetType, new[] { issuerId }, multiIssuerOnly, null);
    }

    /// <summary>
    /// Blank values mean "no filter"; values are trimmed and the asset type lower-cased. Issuers keep the order
    /// given, without duplicates. Unknown liquidity keys are ignored; known ones are put in the legend's order.
    /// The multi-issuer flag is read by <see cref="IsOn"/>.
    /// </summary>
    public static MatrixFilter ToFilter(
        string? assetType, IEnumerable<string?>? issuerIds, string? multiIssuerOnly, IEnumerable<string?>? liquidityKeys)
    {
        string? type = null;
        if (!string.IsNullOrWhiteSpace(assetType))
        {
            type = assetType.Trim().ToLowerInvariant();
        }

        var issuers = new List<string>();
        if (issuerIds != null)
        {
            foreach (string? id in issuerIds)
            {
                if (!string.IsNullOrWhiteSpace(id) && !issuers.Contains(id.Trim()))
                {
                    issuers.Add(id.Trim());
                }
            }
        }

        var parsed = new List<LiquidityClass>();
        if (liquidityKeys != null)
        {
            foreach (string? key in liquidityKeys)
            {
                LiquidityClass? liquidityClass = TokenCatalog.ParseClass(key);
                if (liquidityClass != null)
                {
                    parsed.Add(liquidityClass.Value);
                }
            }
        }

        return new MatrixFilter
        {
            AssetType = type,
            IssuerIds = issuers,
            MultiIssuerOnly = IsOn(multiIssuerOnly),
            LiquidityClasses = LiquidityClasses.Where(c => parsed.Contains(c)).ToList(),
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
            || filter.SelectedIssuers().Count > 0
            || filter.MultiIssuerOnly
            || filter.FiltersLiquidity;
    }

    /// <summary>"/matrix?type=stock&amp;issuer=xstocks&amp;issuer=ondo&amp;multi=true&amp;liq=tradable", or "/matrix" without filter.</summary>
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

        foreach (string issuerId in filter.SelectedIssuers())
        {
            parts.Add(IssuerKey + "=" + Uri.EscapeDataString(issuerId));
        }

        if (filter.MultiIssuerOnly)
        {
            parts.Add(MultiIssuerKey + "=true");
        }

        if (filter.FiltersLiquidity)
        {
            foreach (LiquidityClass liquidityClass in LiquidityClasses)
            {
                if (filter.MatchesLiquidity(liquidityClass))
                {
                    parts.Add(LiquidityKey + "=" + TokenCatalog.ClassKey(liquidityClass));
                }
            }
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
