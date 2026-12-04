using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Models;
using RwaExplorer.Web.Pulse;

namespace RwaExplorer.Web.Controllers;

public class HomeController : Controller
{
    private readonly MatrixReader _reader;
    private readonly PulseService _pulse;

    public HomeController(MatrixReader reader, PulseService pulse)
    {
        _reader = reader;
        _pulse = pulse;
    }

    /// <summary>
    /// Dashboard. Reads the database only, never the API: one query for the latest state of every Solana token,
    /// from which the totals and the lists are computed in memory, plus the daily read ("This week on Solana").
    /// <c>?d=2026-12-05</c> (a shared link) only changes the preview tags, to that day's share card.
    /// </summary>
    public async Task<IActionResult> Index([FromQuery(Name = PulseLinks.DayKey)] string? d, CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> tokens = await _reader.LatestRowsAsync(ct);
        MarketSummary summary = MarketAggregator.Summarize(tokens.Select(t => t.ToMarketRow()));
        DashboardOptions options = DashboardOptions.Default;

        PulseDay? pulse = null;
        PulseDay? shared = null;
        if (tokens.Count > 0)
        {
            DateOnly latest = PulseService.LatestDay(tokens.Max(t => t.SnapshotAtUtc));
            pulse = await _pulse.ForDayAsync(latest, ct);
            shared = pulse;

            DateOnly asked;
            if (PulseLinks.TryParseDay(d, out asked) && asked < latest)
            {
                PulseDay? older = await _pulse.ForDayAsync(asked, ct);
                if (older != null)
                {
                    shared = older;
                }
            }
        }

        var model = new HomeIndexModel(
            summary,
            DashboardFacts.Movers(tokens, options),
            DashboardFacts.HighValueLowLiquidity(tokens, options),
            options,
            pulse,
            shared,
            MatrixInsights.Build(MatrixBuilder.Facts(tokens)));
        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
