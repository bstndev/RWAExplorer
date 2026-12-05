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
    private readonly CatalogReader _reader;
    private readonly DepthService _depth;
    private readonly ILogger<RwasController> _logger;

    public RwasController(CatalogReader reader, DepthService depth, ILogger<RwasController> logger)
    {
        _reader = reader;
        _depth = depth;
        _logger = logger;
    }

    /// <summary>
    /// Every RWA tokenized on Solana; <c>?type=stock&amp;type=bond</c> keeps those asset types,
    /// <c>?class=tradable&amp;class=thin</c> keeps the RWAs whose best class is one of them.
    /// </summary>
    [HttpGet("/rwas")]
    public async Task<IActionResult> Index(
        [FromQuery] string[]? type, [FromQuery(Name = "class")] string[]? liquidityClass, CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        var assetTypes = new List<string>();
        if (type != null)
        {
            foreach (string value in type)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    assetTypes.Add(value.Trim());
                }
            }
        }

        List<LiquidityClass> wantedClasses = TokenCatalog.ParseClasses(liquidityClass);
        IReadOnlyList<TokenStateRow> rows = all;
        if (assetTypes.Count > 0)
        {
            rows = TokenCatalog.Filter(all, new TokenListFilter { AssetTypes = assetTypes });
        }

        MarketSummary summary = MarketAggregator.Summarize(rows.Select(r => r.ToMarketRow()));
        Dictionary<string, List<TokenStateRow>> byRwa = rows
            .GroupBy(r => r.RwaId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var candidates = new List<RwaListItem>();
        foreach (MarketAggregate aggregate in summary.ByRwa)
        {
            List<TokenStateRow> versions = byRwa[aggregate.Key];
            TokenStateRow first = versions[0];
            candidates.Add(new RwaListItem(
                aggregate.Key, first.RwaName, first.RwaSymbol, first.AssetType, aggregate,
                TokenCatalog.MedianChange24hPct(versions), TokenCatalog.BestClass(versions)));
        }

        var classes = new[] { LiquidityClass.Tradable, LiquidityClass.Thin, LiquidityClass.Illiquid, LiquidityClass.NoData };
        var classOptions = new List<FilterOption>();
        foreach (LiquidityClass c in classes)
        {
            classOptions.Add(new FilterOption(
                TokenCatalog.ClassKey(c), LiquidityText.Label(c), candidates.Count(i => i.BestClass == c)));
        }

        List<RwaListItem> items = candidates;
        if (wantedClasses.Count > 0)
        {
            items = candidates.Where(i => wantedClasses.Contains(i.BestClass)).ToList();
        }

        return View(new RwaListModel(
            items, assetTypes, wantedClasses, CatalogPresenter.AssetTypeOptions(all), classOptions));
    }

    /// <summary>One RWA: its Solana versions side by side, with their ±2 % depth.</summary>
    [HttpGet("/rwa/{id}")]
    public async Task<IActionResult> Detail(
        string id, [FromQuery(Name = "class")] string[]? liquidityClass, CancellationToken ct)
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

        var classOptions = new List<FilterOption>();
        foreach (LiquidityClass c in new[] { LiquidityClass.Tradable, LiquidityClass.Thin, LiquidityClass.Illiquid, LiquidityClass.NoData })
        {
            classOptions.Add(new FilterOption(
                TokenCatalog.ClassKey(c), LiquidityText.Label(c), versions.Count(v => v.LiquidityClass == c)));
        }

        var model = new RwaDetailModel(
            rwa, aggregate, comparison, TokenCatalog.MedianChange24hPct(versions), depths, _depth.MinLiquidityUsd,
            TokenCatalog.ParseClasses(liquidityClass), classOptions);
        return View(model);
    }
}
