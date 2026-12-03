using System.Net;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Tests.CoinGecko;

public class CoinGeckoClientTests
{
    [Fact]
    public async Task Demo_plan_uses_public_host_and_demo_header()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Demo);

        await client.GetRwaIssuersAsync();

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://api.coingecko.com/api/v3/rwas/issuers/list", request.RequestUri!.ToString());
        Assert.True(request.Headers.Contains("x-cg-demo-api-key"));
        Assert.False(request.Headers.Contains("x-cg-pro-api-key"));
    }

    [Fact]
    public async Task Pro_plan_uses_pro_host_and_pro_header()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Pro);

        await client.GetRwaIssuersAsync();

        var request = Assert.Single(handler.Requests);
        Assert.StartsWith("https://pro-api.coingecko.com/api/v3/", request.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.True(request.Headers.Contains("x-cg-pro-api-key"));
    }

    [Fact]
    public async Task No_key_means_no_auth_header()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Demo, apiKey: null);

        await client.GetRwaIssuersAsync();

        var request = Assert.Single(handler.Requests);
        Assert.False(request.Headers.Contains("x-cg-demo-api-key"));
    }

    [Fact]
    public async Task Analyst_only_endpoints_are_refused_on_demo_without_any_http_call()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Demo);

        await Assert.ThrowsAsync<PlanRestrictedException>(() => client.GetSolanaWalletBalancesAsync("SomeWallet"));
        await Assert.ThrowsAsync<PlanRestrictedException>(() => client.GetRwaTickersAsync("nvidia"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Error_10005_is_mapped_to_plan_restricted()
    {
        const string body = """{"status":{"error_code":10005,"error_message":"You need a paid plan"}}""";
        var (client, _) = ClientFactory.Create(CoinGeckoPlan.Pro, HttpStatusCode.Unauthorized, body);

        var ex = await Assert.ThrowsAsync<PlanRestrictedException>(() => client.GetRwaAsync("nvidia"));
        Assert.Equal("rwas/nvidia", ex.Endpoint);
    }

    [Fact]
    public async Task Other_errors_do_not_leak_the_api_key()
    {
        var (client, _) = ClientFactory.Create(CoinGeckoPlan.Pro, HttpStatusCode.InternalServerError, "boom", apiKey: "SECRET-KEY");

        var ex = await Assert.ThrowsAsync<CoinGeckoException>(() => client.GetRwaListAsync());
        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.DoesNotContain("SECRET-KEY", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Not_found_returns_null()
    {
        var (client, _) = ClientFactory.Create(CoinGeckoPlan.Demo, HttpStatusCode.NotFound, "{}");

        Assert.Null(await client.GetRwaAsync("does-not-exist"));
    }

    [Fact]
    public async Task Solana_tokens_are_batched_in_one_comma_separated_call()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Pro, body: Fixtures.Read("onchain-solana-tokens-multi.json"));

        var tokens = await client.GetSolanaTokensAsync(["MintA", "MintB"]);

        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("onchain/networks/solana/tokens/multi/MintA,MintB", request.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.NotEmpty(tokens);
    }

    [Fact]
    public async Task Solana_token_batch_size_depends_on_plan()
    {
        var (demo, _) = ClientFactory.Create(CoinGeckoPlan.Demo);
        var (pro, _) = ClientFactory.Create(CoinGeckoPlan.Pro, body: """{"data":[]}""");
        var mints40 = Enumerable.Range(0, 40).Select(i => $"Mint{i}").ToArray();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => demo.GetSolanaTokensAsync(mints40)); // Demo: 30 max
        Assert.Empty(await pro.GetSolanaTokensAsync(mints40));                                           // Pro: 50 max
    }

    [Fact]
    public async Task Empty_inputs_make_no_call()
    {
        var (client, handler) = ClientFactory.Create(CoinGeckoPlan.Pro);

        Assert.Empty(await client.GetSolanaTokensAsync([]));
        Assert.Empty(await client.GetCoinMarketsAsync([]));
        Assert.Empty(handler.Requests);
    }
}
