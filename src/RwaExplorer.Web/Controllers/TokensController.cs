using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Pools;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>Token list and token page.</summary>
public sealed class TokensController : Controller
{
    /// <summary>History shown by the token chart (the page offers 7, 30 and 90 days).</summary>
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromDays(90);

    /// <summary>Points per series sent to the browser; denser histories are thinned (points dropped, never invented).</summary>
    private const int MaxChartPoints = 720;

    private readonly CatalogReader _reader;
    private readonly DepthService _depth;
    private readonly TokenPoolsReader _pools;
    private readonly TimeProvider _time;
    private readonly ILogger<TokensController> _logger;

    public TokensController(
        CatalogReader reader, DepthService depth, TokenPoolsReader pools, TimeProvider time, ILogger<TokensController> logger)
    {
        _reader = reader;
        _depth = depth;
        _pools = pools;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Every Solana token, filtered by the query string so other pages can link to a subset:
    /// <c>/tokens?issuer=…&amp;rwa=…&amp;type=…&amp;class=tradable|thin|illiquid|nodata&amp;q=…</c>.
    /// Database only.
    /// </summary>
    [HttpGet("/tokens")]
    public async Task<IActionResult> Index(
        [FromQuery] string? issuer, [FromQuery] string? rwa, [FromQuery] string? type, [FromQuery(Name = "class")] string? liquidityClass,
        [FromQuery] string? q, CancellationToken ct)
    {
        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        var filter = new TokenListFilter
        {
            IssuerId = Blank(issuer),
            RwaId = Blank(rwa),
            AssetType = Blank(type),
            LiquidityClass = TokenCatalog.ParseClass(liquidityClass),
            Query = Blank(q),
        };

        IReadOnlyList<TokenStateRow> rows = TokenCatalog.Filter(all, filter);

        string? rwaName = null;
        if (filter.RwaId != null)
        {
            TokenStateRow? first = all.FirstOrDefault(r => string.Equals(r.RwaId, filter.RwaId, StringComparison.OrdinalIgnoreCase));
            if (first != null)
            {
                rwaName = first.RwaName;
            }
        }

        var model = new TokenListModel(
            filter,
            rows,
            all.Count,
            CatalogPresenter.IssuerOptions(all),
            CatalogPresenter.AssetTypeOptions(all),
            CatalogPresenter.ClassOptions(all),
            rwaName);
        return View(model);
    }

    /// <summary>
    /// One token. The database gives the KPIs, the history, the other versions and the stored depth; the pools come
    /// live from the API (cached 10 min, "n/a" when unavailable). A stale depth is refreshed in the background.
    /// </summary>
    [HttpGet("/token/{mint}")]
    public async Task<IActionResult> Detail(string mint, CancellationToken ct)
    {
        Token? token = await _reader.FindTokenAsync(mint, ct);
        if (token == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            ViewData["Title"] = "Token not found";
            return View("DetailNotFound", new EmptyStateModel(
                "No Solana RWA token with this mint address.", "Browse all tokens", "/tokens"));
        }

        DepthRefresh.Start(_depth, token.RwaId, _logger);

        IReadOnlyList<TokenStateRow> all = await _reader.LatestRowsAsync(ct);
        TokenStateRow? state = all.FirstOrDefault(r => r.TokenId == token.Id);
        RwaVersionComparison versions = TokenCatalog.CompareVersions(all.Where(r => r.RwaId == token.RwaId));

        DateTime from = _time.GetUtcNow().UtcDateTime - HistoryWindow;
        IReadOnlyDictionary<int, IReadOnlyList<TokenHistoryPoint>> history =
            await _reader.HistoryAsync(new[] { token.Id }, from, ct);
        IReadOnlyList<TokenHistoryPoint> points = TokenHistoryPoint.Thin(history[token.Id], MaxChartPoints);

        TokenDepth? depth = await _depth.GetForTokenAsync(token.Id, ct);
        TokenPoolsResult pools = await _pools.GetAsync(token.Address, ct);

        return View(new TokenDetailModel(token, state, versions, points, depth, pools, _depth.MinLiquidityUsd));
    }

    private static string? Blank(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Trim();
    }
}
