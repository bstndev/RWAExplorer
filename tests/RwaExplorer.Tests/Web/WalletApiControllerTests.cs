using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.Timeout;
using RwaExplorer.Core.Domain;
using RwaExplorer.Core.Wallet;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Wallet;
using RwaExplorer.Tests.Wallet;
using RwaExplorer.Web.Controllers.Api;

namespace RwaExplorer.Tests.Web;

/// <summary>Wallet reader that returns a fixed exposure or throws a fixed exception, and records the addresses asked for.</summary>
internal sealed class FakeWalletReader : IWalletReader
{
    public WalletExposure? Exposure { get; init; }
    public Exception? Error { get; init; }
    public List<string> Addresses { get; } = new List<string>();

    public Task<WalletExposure> GetExposureAsync(string address, CancellationToken ct = default)
    {
        Addresses.Add(address);
        if (Error != null)
        {
            throw Error;
        }

        return Task.FromResult(Exposure!);
    }
}

/// <summary>Runs the controller action and writes its result to a real HTTP response, so the JSON is the one sent.</summary>
public class WalletApiControllerTests
{
    private const string Wallet = SolanaAddressTests.FakeWallet;

    private static readonly IServiceProvider Services = new ServiceCollection()
        .AddLogging()
        .AddControllers()
        .Services
        .BuildServiceProvider();

    private static async Task<(int Status, string? CacheControl, JsonElement Body)> CallAsync(
        FakeWalletReader reader, string address, CancellationToken ct = default)
    {
        var httpContext = new DefaultHttpContext { RequestServices = Services };
        httpContext.Response.Body = new MemoryStream();
        var controller = new WalletApiController(reader, NullLogger<WalletApiController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        IActionResult result = await controller.Get(address, ct);
        await result.ExecuteResultAsync(new ActionContext(httpContext, new RouteData(), new ActionDescriptor()));

        httpContext.Response.Body.Position = 0;
        using JsonDocument document = await JsonDocument.ParseAsync(httpContext.Response.Body, default, CancellationToken.None);
        return (httpContext.Response.StatusCode, httpContext.Response.Headers.CacheControl.ToString(), document.RootElement.Clone());
    }

    private static WalletExposure SampleExposure()
    {
        var token = new WalletRwaToken(1, "5GgRAEmv8ZxF2PR5hY72Qs5x1bnQ6UK2RbTPoqJ3wSwW", "PAXG", "PAX Gold", "gold", "Gold", "xau",
            "commodity", "paxos", "Paxos", 4_000, 150_000, LiquidityClass.Thin);
        var holdings = new[]
        {
            new WalletHolding(token.Mint, 1.5, null, null, "PAXG", "PAX Gold"),
            new WalletHolding("So11111111111111111111111111111111111111112", 2, 150, 300, "SOL", "Solana"),
        };
        return WalletExposureService.Compute(holdings, new[] { token });
    }

    [Fact]
    public async Task Exposure_is_returned_as_camel_case_json_and_never_cached()
    {
        var reader = new FakeWalletReader { Exposure = SampleExposure() };

        (int status, string? cacheControl, JsonElement body) = await CallAsync(reader, " " + Wallet + " ");

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal("no-store", cacheControl);
        Assert.Equal(Wallet, Assert.Single(reader.Addresses)); // trimmed before the lookup

        Assert.True(body.GetProperty("holdsRwa").GetBoolean());
        Assert.Equal(6_000, body.GetProperty("rwaValueUsd").GetDouble());
        Assert.Equal(6_300, body.GetProperty("walletValueUsd").GetDouble());
        JsonElement position = body.GetProperty("positions")[0];
        Assert.Equal("Paxos", position.GetProperty("issuerName").GetString());
        Assert.Equal("Thin", position.GetProperty("liquidityClass").GetString());
        Assert.Equal("ReferencePrice", position.GetProperty("valueSource").GetString());
        Assert.Equal(0.04, position.GetProperty("poolLiquidityShare").GetDouble(), 9);
        Assert.Equal("commodity", body.GetProperty("byAssetType")[0].GetProperty("key").GetString());
        Assert.Equal(1, body.GetProperty("otherTokens").GetProperty("count").GetInt32());
        Assert.False(body.TryGetProperty("walletAddress", out _));
    }

    [Fact]
    public async Task Wallet_without_rwa_gets_the_full_shape()
    {
        var reader = new FakeWalletReader
        {
            Exposure = WalletExposureService.Compute(Array.Empty<WalletHolding>(), Array.Empty<WalletRwaToken>()),
        };

        (int status, _, JsonElement body) = await CallAsync(reader, Wallet);

        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.False(body.GetProperty("holdsRwa").GetBoolean());
        Assert.Equal(0, body.GetProperty("positions").GetArrayLength());
        Assert.Equal(0, body.GetProperty("byIssuer").GetArrayLength());
        Assert.Equal(0, body.GetProperty("rwaValueUsd").GetDouble());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("rwaShare").ValueKind);
        Assert.Equal(0, body.GetProperty("otherTokens").GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("not-a-wallet")]
    [InlineData("0x52908400098527886E0F7030069857D2E4169EE7")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public async Task Invalid_address_gives_400_without_calling_the_reader(string address)
    {
        var reader = new FakeWalletReader();

        (int status, string? cacheControl, JsonElement body) = await CallAsync(reader, address);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal("no-store", cacheControl);
        Assert.Equal("invalid_address", body.GetProperty("error").GetString());
        Assert.Empty(reader.Addresses);
    }

    [Fact]
    public async Task Plan_restriction_gives_503_with_a_message()
    {
        var reader = new FakeWalletReader
        {
            Error = new PlanRestrictedException("onchain/wallets/" + Wallet + "/balances", CoinGeckoPlan.Pro, HttpStatusCode.Unauthorized),
        };

        (int status, _, JsonElement body) = await CallAsync(reader, Wallet);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        Assert.Equal("plan_restricted", body.GetProperty("error").GetString());
        string message = body.GetProperty("message").GetString()!;
        Assert.Contains("plan", message, StringComparison.Ordinal);
        Assert.DoesNotContain(Wallet, message, StringComparison.Ordinal);
    }

    public static TheoryData<Exception> UpstreamFailures()
    {
        return new TheoryData<Exception>
        {
            new CoinGeckoException("CoinGecko 500 on 'onchain/wallets/" + Wallet + "/balances': boom", HttpStatusCode.InternalServerError),
            new HttpRequestException("connection refused"),
            new TimeoutRejectedException("attempt timed out"),
            new TaskCanceledException("HttpClient timeout"),
        };
    }

    [Theory]
    [MemberData(nameof(UpstreamFailures))]
    public async Task Upstream_failures_give_502_without_details(Exception error)
    {
        var reader = new FakeWalletReader { Error = error };

        (int status, string? cacheControl, JsonElement body) = await CallAsync(reader, Wallet);

        Assert.Equal(StatusCodes.Status502BadGateway, status);
        Assert.Equal("no-store", cacheControl);
        Assert.Equal("upstream_error", body.GetProperty("error").GetString());
        string raw = body.GetRawText();
        Assert.DoesNotContain(Wallet, raw, StringComparison.Ordinal);
        Assert.DoesNotContain("boom", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Client_cancellation_is_not_turned_into_an_error_response()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var reader = new FakeWalletReader { Error = new OperationCanceledException(cts.Token) };

        await Assert.ThrowsAsync<OperationCanceledException>(() => CallAsync(reader, Wallet, cts.Token));
    }

    [Fact]
    public void Route_is_attribute_based()
    {
        RouteAttribute route = Assert.Single(typeof(WalletApiController).GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>());
        Assert.Equal("api/wallet", route.Template);
        HttpGetAttribute get = Assert.Single(typeof(WalletApiController).GetMethod(nameof(WalletApiController.Get))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>());
        Assert.Equal("{address}", get.Template);
    }
}
