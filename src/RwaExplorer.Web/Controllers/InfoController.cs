using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>Methodology and legal notice.</summary>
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

    /// <summary>Legal notice. The domain comes from "Site:Domain", else the request host; the host from "Site:HostName".</summary>
    [HttpGet("/legal")]
    public IActionResult Legal()
    {
        string? domain = _configuration["Site:Domain"];
        if (string.IsNullOrWhiteSpace(domain))
        {
            domain = Request.Host.Host;
        }

        string? hostName = _configuration["Site:HostName"];
        if (string.IsNullOrWhiteSpace(hostName))
        {
            hostName = null;
        }

        return View(new LegalModel(domain.Trim(), hostName));
    }
}
