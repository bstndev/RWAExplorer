using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Polly;
using RwaExplorer.Core.Wallet;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Wallet;

namespace RwaExplorer.Web.Controllers.Api;

/// <summary>
/// RWA exposure of a Solana wallet. Responses are never cached by browsers or proxies (Cache-Control: no-store),
/// and the address is never logged. Rate limited per client IP (<see cref="WalletRateLimit"/>): 429 rate_limited.
/// </summary>
[ApiController]
[Route("api/wallet")]
[EnableRateLimiting(WalletRateLimit.PolicyName)]
public sealed class WalletApiController : ControllerBase
{
    /// <summary>camelCase, enums as names (e.g. "Tradable"), like the other JSON endpoints.</summary>
    internal static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private readonly IWalletReader _reader;
    private readonly ILogger<WalletApiController> _logger;

    public WalletApiController(IWalletReader reader, ILogger<WalletApiController> logger)
    {
        _reader = reader;
        _logger = logger;
    }

    /// <summary>
    /// 200: the exposure (also when the wallet holds no RWA: empty positions, zero RWA value).
    /// 400 invalid_address: not a Solana address.
    /// 503 plan_restricted: the CoinGecko plan of this deployment has no wallet endpoint. 503 rather than 403:
    /// the caller has no credential to fix; the feature is unavailable on this server.
    /// 502 upstream_error: CoinGecko failed or timed out.
    /// </summary>
    [HttpGet("{address}")]
    public async Task<IActionResult> Get(string address, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        string? normalized = SolanaAddress.Normalize(address);
        if (normalized == null)
        {
            return Error(StatusCodes.Status400BadRequest, "invalid_address", "This is not a valid Solana wallet address.");
        }

        WalletExposure exposure;
        try
        {
            exposure = await _reader.GetExposureAsync(normalized, ct);
        }
        catch (PlanRestrictedException)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, "plan_restricted",
                "Wallet analysis needs a paid CoinGecko API plan (Analyst or above), which this deployment does not use.");
        }
        catch (CoinGeckoException ex)
        {
            // The exception message contains the request path, hence the wallet address: only the status is logged.
            _logger.LogWarning("Wallet balances request failed: CoinGecko status {Status}", (int?)ex.StatusCode);
            return UpstreamError();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("Wallet balances request failed: {Error}", ex.HttpRequestError);
            return UpstreamError();
        }
        catch (ExecutionRejectedException ex)
        {
            // Resilience pipeline: attempt timeout or open circuit breaker.
            _logger.LogWarning("Wallet balances request rejected: {Reason}", ex.GetType().Name);
            return UpstreamError();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Wallet balances request timed out");
            return UpstreamError();
        }

        return new JsonResult(exposure, JsonOptions) { StatusCode = StatusCodes.Status200OK };
    }

    private static JsonResult UpstreamError()
    {
        return Error(StatusCodes.Status502BadGateway, "upstream_error", "The market data provider did not answer. Please try again later.");
    }

    private static JsonResult Error(int status, string error, string message)
    {
        return new JsonResult(new { error, message }, JsonOptions) { StatusCode = status };
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
