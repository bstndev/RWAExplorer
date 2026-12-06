using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>Introduction, methodology and legal notice.</summary>
public sealed class InfoController : Controller
{
    private readonly CatalogReader _reader;
    private readonly IOptions<DepthOptions> _depthOptions;
    private readonly IConfiguration _configuration;

    public InfoController(CatalogReader reader, IOptions<DepthOptions> depthOptions, IConfiguration configuration)
    {
        _reader = reader;
        _depthOptions = depthOptions;
        _configuration = configuration;
    }

    /// <summary>Introduction for first-time visitors: what the site shows, the demo video and the project links.</summary>
    [HttpGet("/intro")]
    public IActionResult Intro()
    {
        return View();
    }

    /// <summary>Methodology: every number on this page comes from the code or the database, none is written by hand.</summary>
    [HttpGet("/about")]
    public async Task<IActionResult> About(CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> rows = await _reader.LatestRowsAsync(ct);
        MarketSummary summary = MarketAggregator.Summarize(rows.Select(r => r.ToMarketRow()));
        DateTime? asOf = null;
        if (rows.Count > 0)
        {
            asOf = rows.Max(r => r.SnapshotAtUtc);
        }

        var model = new AboutModel(
            TokenCatalog.Coverage(rows),
            summary.Totals,
            LiquidityThresholds.Default,
            ValuationSettings.Default,
            asOf,
            await _reader.SyncStatesAsync(ct),
            _depthOptions.Value.MaxAgeMinutes);
        return View(model);
    }

    /// <summary>Legal notice. The domain comes from "Site:Domain", else the request host.</summary>
    [HttpGet("/legal")]
    public IActionResult Legal()
    {
        string? domain = _configuration["Site:Domain"];
        if (string.IsNullOrWhiteSpace(domain))
        {
            domain = Request.Host.Host;
        }

        return View(new LegalModel(domain.Trim()));
    }
}
