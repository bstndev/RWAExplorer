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
    private readonly CatalogReader _reader;
    private readonly DepthService _depth;
    private readonly TokenPoolsReader _pools;
    private readonly ILogger<TokensController> _logger;

    public TokensController(
        CatalogReader reader, DepthService depth, TokenPoolsReader pools, ILogger<TokensController> logger)
    {
        _reader = reader;
        _depth = depth;
        _pools = pools;
        _logger = logger;
    }

    /// <summary>
    /// Every Solana token, filtered by the query string so other pages can link to a subset:
    /// <c>/tokens?issuer=…&amp;rwa=…&amp;type=…&amp;class=tradable|thin|illiquid|nodata&amp;q=…</c>.
    /// Tokens without liquidity data are left out unless <c>class=nodata</c> or <c>nodata=true</c> asks for them.
    /// Database only.
    /// </summary>
    [HttpGet("/tokens")]
    public async Task<IActionResult> Index(
        [FromQuery] string? issuer, [FromQuery] string? rwa, [FromQuery] string? type, [FromQuery(Name = "class")] string? liquidityClass,
        [FromQuery] string? q, [FromQuery(Name = NoDataVisibility.QueryKey)] string? nodata, CancellationToken ct)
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
        bool showNoData = NoDataVisibility.IsShown(nodata);
        int hiddenCount = 0;
        if (filter.LiquidityClass == null && !showNoData)
        {
            rows = NoDataVisibility.Hide(rows, out hiddenCount);
        }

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
            rwaName,
            hiddenCount,
            NoDataVisibility.ShowMoreUrl(Request),
            showNoData);
        return View(model);
    }

    /// <summary>
    /// One token. The database gives the KPIs, the other versions and the stored depth; the pools come
    /// live from the API (cached 10 min, "n/a" when unavailable). A stale depth is refreshed in the background.
    /// </summary>
    [HttpGet("/token/{mint}")]
    public async Task<IActionResult> Detail(
        string mint, [FromQuery] string? depth, [FromQuery] string? pools, CancellationToken ct)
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

        TokenDepth? tokenDepth = await _depth.GetForTokenAsync(token.Id, ct);
        TokenPoolsResult tokenPools = await _pools.GetAsync(token.Address, ct);

        return View(new TokenDetailModel(
            token, state, versions, tokenDepth, tokenPools, _depth.MinLiquidityUsd, IsAll(depth), IsAll(pools)));
    }

    private static bool IsAll(string? value)
    {
        return string.Equals(value, "all", StringComparison.OrdinalIgnoreCase);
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
