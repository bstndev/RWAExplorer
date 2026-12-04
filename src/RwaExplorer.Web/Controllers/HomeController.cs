using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

public class HomeController : Controller
{
    private readonly MarketReader _reader;

    public HomeController(MarketReader reader)
    {
        _reader = reader;
    }

    /// <summary>Dashboard. Reads the database only, never the API.</summary>
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        MarketSummary summary = await _reader.SummaryAsync(ct);
        return View(new HomeIndexModel(summary));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
