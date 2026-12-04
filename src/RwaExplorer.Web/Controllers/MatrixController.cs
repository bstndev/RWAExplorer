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
    /// <c>?type=stock&amp;issuer=xstocks&amp;issuer=ondo&amp;multi=true&amp;liq=tradable&amp;liq=thin</c>
    /// (<c>issuer</c> and <c>liq</c> can repeat); <c>all=true</c> shows every row instead of the largest ones.
    /// </summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery(Name = MatrixQuery.AssetTypeKey)] string? type,
        [FromQuery(Name = MatrixQuery.IssuerKey)] string[]? issuer,
        [FromQuery(Name = MatrixQuery.MultiIssuerKey)] string? multi,
        [FromQuery(Name = MatrixQuery.LiquidityKey)] string[]? liq,
        [FromQuery(Name = MatrixQuery.ShowAllKey)] string? all,
        CancellationToken ct)
    {
        MatrixFilter filter = MatrixQuery.ToFilter(type, issuer, multi, liq);
        IReadOnlyList<TokenStateRow> tokens = await _reader.LatestRowsAsync(ct);
        return View(MatrixPageModel.Create(tokens, filter, MatrixQuery.IsOn(all)));
    }
}
