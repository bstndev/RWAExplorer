using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using RwaExplorer.Web.Controllers.Api;

namespace RwaExplorer.Web;

/// <summary>
/// Rate limit of <c>/api/wallet</c>: each lookup that misses the 60 s cache spends CoinGecko calls on the
/// server's API key, so one client gets <see cref="PermitLimit"/> lookups per <see cref="Window"/>.
/// Clients are told apart by IP address (the real client IP behind the reverse proxy, see UseForwardedHeaders).
/// The other pages read only the database and are covered by the reverse proxy's general limit.
/// </summary>
public static class WalletRateLimit
{
    public const string PolicyName = "wallet";
    public const int PermitLimit = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static void Configure(RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = OnRejectedAsync;
        options.AddPolicy(PolicyName, Partition);
    }

    /// <summary>One fixed window per client IP, no queue: a request over the limit is rejected at once.</summary>
    public static RateLimitPartition<string> Partition(HttpContext context)
    {
        return RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), key => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PermitLimit,
            Window = Window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    /// <summary>The client IP; requests without one (tests, in-process calls) share a single partition.</summary>
    public static string ClientKey(HttpContext context)
    {
        IPAddress? ip = context.Connection.RemoteIpAddress;
        if (ip == null)
        {
            return "unknown";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.ToString();
    }

    /// <summary>429 with Retry-After and the same JSON error shape as the other wallet API errors.</summary>
    public static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken ct)
    {
        HttpResponse response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.CacheControl = "no-store";

        int retryAfterSeconds = (int)Math.Ceiling(Window.TotalSeconds);
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        }

        response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        var body = new
        {
            error = "rate_limited",
            message = "Too many wallet lookups from this address. Please wait a minute and try again.",
            retryAfterSeconds,
        };
        await response.WriteAsJsonAsync(body, WalletApiController.JsonOptions, ct);
    }
}
