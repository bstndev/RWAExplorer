using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

public class HomeController : Controller
{
    private readonly MatrixReader _reader;

    public HomeController(MatrixReader reader)
    {
        _reader = reader;
    }

    /// <summary>
    /// Dashboard. Reads the database only, never the API: one query for the latest state of every Solana token,
    /// from which the totals and the lists are computed in memory.
    /// </summary>
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> tokens = await _reader.LatestRowsAsync(ct);
        MarketSummary summary = MarketAggregator.Summarize(tokens.Select(t => t.ToMarketRow()));
        DashboardOptions options = DashboardOptions.Default;

        var model = new HomeIndexModel(
            summary,
            DashboardFacts.Movers(tokens, options),
            DashboardFacts.MostLiquid(tokens, options),
            DashboardFacts.MostTraded(tokens, options),
            options,
            MatrixInsights.Build(MatrixBuilder.Facts(tokens)));
        return View(model);
    }

    /// <summary>
    /// Error page, reached by re-execution: "/error/500" after an unhandled exception, "/error/{code}" for an HTTP
    /// error without a body (unknown address, etc.). Any method is accepted, so a failed POST also gets the page.
    /// </summary>
    [Route("/error/{statusCode:int}")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error(int statusCode)
    {
        string? requestId = Activity.Current?.Id;
        if (requestId == null)
        {
            requestId = HttpContext.TraceIdentifier;
        }

        ErrorViewModel model = ErrorViewModel.ForStatus(statusCode, requestId);
        Response.StatusCode = model.StatusCode;
        return View(model);
    }
}
