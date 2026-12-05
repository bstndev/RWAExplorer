using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>Issuer list and issuer page. Database only.</summary>
public sealed class IssuersController : Controller
{
    private readonly CatalogReader _reader;

    public IssuersController(CatalogReader reader)
    {
        _reader = reader;
    }

    [HttpGet("/issuers")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        MarketSummary summary = MarketAggregator.Summarize(all.Select(r => r.ToMarketRow()));

        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (TokenStateRow row in all)
        {
            if (!string.IsNullOrWhiteSpace(row.IssuerId))
            {
                names[row.IssuerId] = row.IssuerName;
            }
        }

        var items = new List<IssuerListItem>();
        foreach (MarketAggregate aggregate in summary.ByIssuer)
        {
            bool known = aggregate.Key != MarketAggregator.UnknownKey;
            string? name = null;
            if (known)
            {
                names.TryGetValue(aggregate.Key, out name);
            }

            items.Add(new IssuerListItem(aggregate.Key, CatalogPresenter.IssuerLabel(aggregate.Key, name), known, aggregate));
        }

        return View(new IssuerListModel(items));
    }

    [HttpGet("/issuer/{id}")]
    public async Task<IActionResult> Detail(string id, [FromQuery(Name = NoDataVisibility.QueryKey)] string? nodata, CancellationToken ct)
    {
        Issuer? issuer = await _reader.FindIssuerAsync(id, ct);
        if (issuer == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            ViewData["Title"] = "Issuer not found";
            return View("DetailNotFound", new EmptyStateModel("No issuer with this id.", "Browse all issuers", "/issuers"));
        }

        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        IReadOnlyList<TokenStateRow> rows = TokenCatalog.Filter(all, new TokenListFilter { IssuerId = issuer.Id });

        MarketAggregate? aggregate = null;
        IReadOnlyList<MarketAggregate> byAssetType = Array.Empty<MarketAggregate>();
        if (rows.Count > 0)
        {
            MarketSummary summary = MarketAggregator.Summarize(rows.Select(r => r.ToMarketRow()));
            aggregate = summary.Totals;
            byAssetType = summary.ByAssetType;
        }

        IReadOnlyList<TokenStateRow> tableRows = rows;
        int hiddenCount = 0;
        if (!NoDataVisibility.IsShown(nodata))
        {
            tableRows = NoDataVisibility.Hide(rows, out hiddenCount);
        }

        return View(new IssuerDetailModel(issuer, aggregate, rows, tableRows, hiddenCount, NoDataVisibility.ShowMoreUrl(Request), byAssetType));
    }
}
