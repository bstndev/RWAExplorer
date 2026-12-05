using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>RWA × Solana issuer matrix. Reads the database only, never the API.</summary>
[Route("matrix")]
public sealed class MatrixController : Controller
{
    private readonly MatrixReader _reader;

    public MatrixController(MatrixReader reader)
    {
        _reader = reader;
    }

    /// <summary>
    /// The matrix, filtered by the query string:
    /// <c>?type=stock&amp;type=commodity&amp;issuer=xstocks&amp;issuer=ondo&amp;multi=true&amp;liq=tradable&amp;liq=thin</c>
    /// (<c>type</c>, <c>issuer</c> and <c>liq</c> can repeat); every row is returned: the page shows them 25 at a time in the browser.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery(Name = MatrixQuery.AssetTypeKey)] string[]? type,
        [FromQuery(Name = MatrixQuery.IssuerKey)] string[]? issuer,
        [FromQuery(Name = MatrixQuery.MultiIssuerKey)] string? multi,
        [FromQuery(Name = MatrixQuery.LiquidityKey)] string[]? liq,
        CancellationToken ct)
    {
        MatrixFilter filter = MatrixQuery.ToFilter(type, issuer, multi, liq);
        IReadOnlyList<TokenStateRow> tokens = await _reader.LatestRowsAsync(ct);
        return View(MatrixPageModel.Create(tokens, filter));
    }
}
