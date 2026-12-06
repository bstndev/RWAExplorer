using System.Net;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using RwaExplorer.Web;

namespace RwaExplorer.Tests.Web;

public class WalletRateLimitTests
{
    private static DefaultHttpContext Request(string? ip)
    {
        var context = new DefaultHttpContext();
        if (ip != null)
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        }

        return context;
    }

    private static RateLimiter LimiterFor(HttpContext context)
    {
        RateLimitPartition<string> partition = WalletRateLimit.Partition(context);
        return partition.Factory(partition.PartitionKey);
    }

    [Fact]
    public void A_client_gets_the_permit_limit_then_is_rejected()
    {
        using RateLimiter limiter = LimiterFor(Request("203.0.113.7"));

        for (int i = 0; i < WalletRateLimit.PermitLimit; i++)
        {
            using RateLimitLease lease = limiter.AttemptAcquire();
            Assert.True(lease.IsAcquired);
        }

        using RateLimitLease rejected = limiter.AttemptAcquire();
        Assert.False(rejected.IsAcquired);
        Assert.True(rejected.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter));
        Assert.True(retryAfter <= WalletRateLimit.Window);
    }

    [Fact]
    public void Clients_are_partitioned_by_ip()
    {
        Assert.Equal("203.0.113.7", WalletRateLimit.ClientKey(Request("203.0.113.7")));
        Assert.NotEqual(WalletRateLimit.ClientKey(Request("203.0.113.7")), WalletRateLimit.ClientKey(Request("203.0.113.8")));
    }

    [Fact]
    public void An_ipv4_mapped_address_counts_as_the_ipv4_client()
    {
        Assert.Equal("203.0.113.7", WalletRateLimit.ClientKey(Request("::ffff:203.0.113.7")));
    }

    [Fact]
    public void Requests_without_ip_share_one_partition()
    {
        Assert.Equal("unknown", WalletRateLimit.ClientKey(Request(null)));
    }

    [Fact]
    public async Task Rejection_is_a_json_429_with_retry_after()
    {
        DefaultHttpContext context = Request("203.0.113.7");
        context.Response.Body = new MemoryStream();
        using RateLimiter limiter = LimiterFor(context);
        for (int i = 0; i < WalletRateLimit.PermitLimit; i++)
        {
            limiter.AttemptAcquire().Dispose();
        }

        using RateLimitLease lease = limiter.AttemptAcquire();
        await WalletRateLimit.OnRejectedAsync(new OnRejectedContext { HttpContext = context, Lease = lease }, CancellationToken.None);

        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        int retryAfter = int.Parse(context.Response.Headers.RetryAfter.ToString());
        Assert.InRange(retryAfter, 1, 60);

        context.Response.Body.Position = 0;
        using JsonDocument body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("rate_limited", body.RootElement.GetProperty("error").GetString());
        Assert.Equal(retryAfter, body.RootElement.GetProperty("retryAfterSeconds").GetInt32());
    }
}
