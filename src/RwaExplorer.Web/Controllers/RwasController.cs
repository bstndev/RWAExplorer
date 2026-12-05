using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>RWA list and RWA page. Database only; a stale depth is refreshed in the background.</summary>
public sealed class RwasController : Controller
{
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromDays(90);
    private const int MaxChartPoints = 720;

    private readonly CatalogReader _reader;
    private readonly DepthService _depth;
    private readonly TimeProvider _time;
    private readonly ILogger<RwasController> _logger;

    public RwasController(CatalogReader reader, DepthService depth, TimeProvider time, ILogger<RwasController> logger)
    {
        _reader = reader;
        _depth = depth;
        _time = time;
        _logger = logger;
    }

    /// <summary>Every RWA tokenized on Solana; <c>?type=stock</c> keeps one asset type.</summary>
    [HttpGet("/rwas")]
    public async Task<IActionResult> Index([FromQuery] string? type, CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        string? assetType = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
        IReadOnlyList<TokenStateRow> rows = all;
        if (assetType != null)
        {
            rows = TokenCatalog.Filter(all, new TokenListFilter { AssetType = assetType });
        }

        MarketSummary summary = MarketAggregator.Summarize(rows.Select(r => r.ToMarketRow()));
        Dictionary<string, List<TokenStateRow>> byRwa = rows
            .GroupBy(r => r.RwaId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var items = new List<RwaListItem>();
        foreach (MarketAggregate aggregate in summary.ByRwa)
        {
            List<TokenStateRow> versions = byRwa[aggregate.Key];
            TokenStateRow first = versions[0];
            items.Add(new RwaListItem(
                aggregate.Key, first.RwaName, first.RwaSymbol, first.AssetType, aggregate,
                TokenCatalog.MedianChange24hPct(versions), TokenCatalog.BestClass(versions)));
        }

        return View(new RwaListModel(items, assetType, CatalogPresenter.AssetTypeOptions(all)));
    }

    /// <summary>One RWA: its Solana versions side by side, their price history and their ±2 % depth.</summary>
    [HttpGet("/rwa/{id}")]
    public async Task<IActionResult> Detail(string id, CancellationToken ct)
    {
        Rwa? rwa = await _reader.FindRwaAsync(id, ct);
        if (rwa == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            ViewData["Title"] = "RWA not found";
            return View("DetailNotFound", new EmptyStateModel("No RWA with this id.", "Browse all RWAs", "/rwas"));
        }

        DepthRefresh.Start(_depth, rwa.Id, _logger);

        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        List<TokenStateRow> versions = all.Where(r => r.RwaId == rwa.Id).ToList();
        RwaVersionComparison comparison = TokenCatalog.CompareVersions(versions);

        MarketAggregate? aggregate = null;
        if (versions.Count > 0)
        {
            aggregate = MarketAggregator.Summarize(versions.Select(v => v.ToMarketRow())).Totals;
        }

        IReadOnlyList<TokenDepth> depthRows = await _depth.GetAsync(rwa.Id, ct);
        Dictionary<int, TokenDepth> depths = depthRows.ToDictionary(d => d.TokenId);

        DateTime from = _time.GetUtcNow().UtcDateTime - HistoryWindow;
        IReadOnlyDictionary<int, IReadOnlyList<TokenHistoryPoint>> history =
            await _reader.HistoryAsync(comparison.Versions.Select(v => v.Token.TokenId).ToList(), from, ct);
        var series = new List<ChartSeries>();
        foreach (RwaVersion version in comparison.Versions)
        {
            IReadOnlyList<TokenHistoryPoint> points = TokenHistoryPoint.Thin(history[version.Token.TokenId], MaxChartPoints);
            if (points.Any(p => p.PriceUsd != null))
            {
                string label = CatalogFormat.Symbol(version.Token.Symbol, version.Token.RwaName)
                    + " (" + CatalogPresenter.IssuerLabel(version.Token.IssuerId ?? MarketAggregator.UnknownKey, version.Token.IssuerName) + ")";
                series.Add(CatalogPresenter.Series(label, points, p => p.PriceUsd));
            }
        }

        var model = new RwaDetailModel(rwa, aggregate, comparison, TokenCatalog.MedianChange24hPct(versions), depths, series, _depth.MinLiquidityUsd);
        return View(model);
    }
}
