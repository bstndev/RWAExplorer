using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.Controllers;

/// <summary>
/// RWA exposure of a Solana wallet. The page is a shell: the browser reads the address (typed, pasted, from the URL or
/// from a connected wallet) and calls <c>/api/wallet/{address}</c>. The server never renders, logs or stores an address.
/// </summary>
public sealed class WalletController : Controller
{
    private readonly WalletOptions _options;

    public WalletController(IOptions<WalletOptions> options)
    {
        _options = options.Value;
    }

    [HttpGet("/wallet")]
    public IActionResult Index()
    {
        return View(WalletPageModel.Create(_options));
    }
}
