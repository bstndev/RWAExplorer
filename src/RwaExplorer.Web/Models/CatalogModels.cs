using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Pools;

namespace RwaExplorer.Web.Models;

/// <summary>An option of a filter drop-down: query string value, label, number of tokens.</summary>
public sealed record FilterOption(string Value, string Label, int Count);

/// <summary>Liquidity class pills (check boxes) shared by the RWA, token and matrix pages.</summary>
/// <param name="Name">Query string parameter.</param>
/// <param name="Selected">Query string values of the classes ticked; none ticked means every class.</param>
/// <param name="ShowCounts">Show the number of items of each class.</param>
public sealed record ClassFilterModel(
    string Name, IReadOnlyList<FilterOption> Options, IReadOnlyList<string> Selected, bool ShowCounts);

/// <summary>Token table shared by the token list and the issuer page.</summary>
/// <param name="TableId">Id of the table element (the text filter targets it).</param>
public sealed record TokenTableModel(IReadOnlyList<TokenStateRow> Rows, string TableId, bool ShowIssuer = true);

/// <summary>/tokens</summary>
/// <param name="TotalCount">Tokens before filtering.</param>
/// <param name="RwaName">Name of the RWA filtered on, when there is one.</param>
public sealed record TokenListModel(
    TokenListFilter Filter,
    IReadOnlyList<TokenStateRow> Rows,
    int TotalCount,
    IReadOnlyList<FilterOption> Issuers,
    IReadOnlyList<FilterOption> AssetTypes,
    IReadOnlyList<FilterOption> Classes,
    string? RwaName);

/// <summary>A price or value series of a chart: one point per stored snapshot (x in Unix milliseconds).</summary>
public sealed record ChartSeries(string Label, IReadOnlyList<ChartPoint> Points);

public sealed record ChartPoint(long X, double? Y);

/// <summary>/token/{mint}</summary>
/// <param name="State">Latest snapshot; null when the market sync has not seen the token yet.</param>
/// <param name="Versions">Every Solana version of the same RWA, this one included.</param>
/// <param name="Depth">Stored ±2 % depth; null when never fetched.</param>
/// <param name="DepthMinLiquidityUsd">DEX liquidity under which an RWA's depth is not fetched (0: no threshold).</param>
/// <param name="ShowAllDepthPools">All the pools of the depth table, not only the first <see cref="PreviewPoolCount"/>.</param>
/// <param name="ShowAllPools">All the live pools, not only the first <see cref="PreviewPoolCount"/>.</param>
public sealed record TokenDetailModel(
    Token Token,
    TokenStateRow? State,
    RwaVersionComparison Versions,
    TokenDepth? Depth,
    TokenPoolsResult Pools,
    double DepthMinLiquidityUsd,
    bool ShowAllDepthPools,
    bool ShowAllPools)
{
    /// <summary>Pools listed before "Show more".</summary>
    public const int PreviewPoolCount = 5;
}

/// <summary>A row of /rwas.</summary>
/// <param name="Change24hPct">Median 24-hour price change of the versions, in percent.</param>
/// <param name="BestClass">Liquidity class of the most tradable version.</param>
public sealed record RwaListItem(
    string RwaId,
    string Name,
    string Symbol,
    string? AssetType,
    MarketAggregate Aggregate,
    double? Change24hPct,
    LiquidityClass BestClass);

/// <summary>/rwas</summary>
public sealed record RwaListModel(
    IReadOnlyList<RwaListItem> Items,
    IReadOnlyList<string> SelectedTypes,
    IReadOnlyList<LiquidityClass> LiquidityClasses,
    IReadOnlyList<FilterOption> AssetTypes,
    IReadOnlyList<FilterOption> Classes)
{
    /// <summary>True when at least one filter is applied.</summary>
    public bool IsFiltered
    {
        get { return SelectedTypes.Count > 0 || LiquidityClasses.Count > 0; }
    }
}

/// <summary>/rwa/{id}</summary>
/// <param name="Aggregate">Totals of the RWA's Solana tokens; null when it has none.</param>
/// <param name="Depths">Stored depth by token id; a token without entry was never fetched.</param>
/// <param name="DepthMinLiquidityUsd">DEX liquidity under which an RWA's depth is not fetched (0: no threshold).</param>
public sealed record RwaDetailModel(
    Rwa Rwa,
    MarketAggregate? Aggregate,
    RwaVersionComparison Comparison,
    double? Change24hPct,
    IReadOnlyDictionary<int, TokenDepth> Depths,
    double DepthMinLiquidityUsd,
    IReadOnlyList<LiquidityClass> LiquidityClasses,
    IReadOnlyList<FilterOption> Classes);

/// <summary>A row of /issuers.</summary>
public sealed record IssuerListItem(string IssuerId, string Name, bool IsKnown, MarketAggregate Aggregate);

/// <summary>/issuers</summary>
public sealed record IssuerListModel(IReadOnlyList<IssuerListItem> Items);

/// <summary>/issuer/{id}</summary>
/// <param name="Rows">Every token of the issuer: the class breakdown counts them.</param>
/// <param name="Shown">The tokens left by the class filter: the table lists them.</param>
public sealed record IssuerDetailModel(
    Issuer Issuer,
    MarketAggregate? Aggregate,
    IReadOnlyList<TokenStateRow> Rows,
    IReadOnlyList<MarketAggregate> ByAssetType,
    IReadOnlyList<TokenStateRow> Shown,
    IReadOnlyList<LiquidityClass> LiquidityClasses,
    IReadOnlyList<FilterOption> Classes);

/// <summary>/about</summary>
public sealed record AboutModel(
    ValueCoverage Coverage,
    MarketAggregate Totals,
    LiquidityThresholds Thresholds,
    ValuationSettings Valuation,
    DateTime? DataAsOfUtc,
    IReadOnlyList<SyncState> Jobs,
    int DepthMaxAgeMinutes);

/// <summary>/legal</summary>
/// <param name="Domain">Domain of the site (contact address); from configuration, else the request host.</param>
/// <param name="HostName">Hosting provider; null when not configured.</param>
public sealed record LegalModel(string Domain, string? HostName);

/// <summary>A drop-down of check boxes for one query string parameter (several values allowed).</summary>
/// <param name="Name">Query string parameter.</param>
/// <param name="AllLabel">Text shown when nothing is checked ("All issuers").</param>
public sealed record MultiFilterModel(
    string Name, string Label, string AllLabel, IReadOnlyList<FilterOption> Options, IReadOnlyList<string> Selected)
{
    public bool IsSelected(string value)
    {
        foreach (string s in Selected)
        {
            if (string.Equals(s, value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The button text: the all-label, the single label, or a count.</summary>
    public string Summary
    {
        get
        {
            var labels = new List<string>();
            foreach (FilterOption o in Options)
            {
                if (IsSelected(o.Value))
                {
                    labels.Add(o.Label);
                }
            }

            if (labels.Count == 0)
            {
                return AllLabel;
            }

            if (labels.Count == 1)
            {
                return labels[0];
            }

            return labels.Count + " selected";
        }
    }
}
