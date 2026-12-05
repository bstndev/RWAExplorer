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

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
