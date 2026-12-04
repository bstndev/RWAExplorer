using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Pools;
using RwaExplorer.Tests.Sync;

namespace RwaExplorer.Tests.Pools;

public class TokenPoolsReaderTests
{
    private const string Mint = "Xsc9qvGR1efVDFGLrVsmkzv3qi45LTBjeUKSPmx9qEh";

    // Shape of /onchain/networks/solana/tokens/{mint}/pools: numbers come as strings.
    private const string PoolsBody = """
        {
          "data": [
            { "id": "solana_small", "type": "pool", "attributes": {
                "address": "PoolSmall", "name": "NVDAx / SOL", "base_token_price_usd": "180.5",
                "reserve_in_usd": "1200.5", "volume_usd": { "h24": "300" }, "pool_created_at": "2026-07-01T00:00:00Z" } },
            { "id": "solana_big", "type": "pool", "attributes": {
                "address": "PoolBig", "name": "NVDAx / USDC", "base_token_price_usd": "181.0",
                "reserve_in_usd": "250000", "volume_usd": { "h24": "90000" }, "pool_created_at": "2026-06-01T00:00:00Z" } },
            { "id": "solana_broken", "type": "pool", "attributes": {
                "address": "PoolBroken", "name": "NVDAx / ?", "base_token_price_usd": null,
                "reserve_in_usd": "-5", "volume_usd": null, "pool_created_at": null } }
          ]
        }
        """;

    private sealed class SwitchableHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            string body = Status == HttpStatusCode.OK ? PoolsBody : "{\"error\":\"boom\"}";
            var response = new HttpResponseMessage(Status)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    private static (TokenPoolsReader Reader, SwitchableHandler Handler, MemoryCache Cache) Create(string? apiKey = "test-key")
    {
        var handler = new SwitchableHandler();
        IOptions<CoinGeckoOptions> options = Options.Create(new CoinGeckoOptions { Plan = CoinGeckoPlan.Demo, ApiKey = apiKey });
        var client = new CoinGeckoClient(new HttpClient(handler), options);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var reader = new TokenPoolsReader(client, cache, options, time, NullLogger<TokenPoolsReader>.Instance);
        return (reader, handler, cache);
    }

    [Fact]
    public async Task Returns_pools_largest_reserve_first_with_unusable_numbers_as_null()
    {
        (TokenPoolsReader reader, SwitchableHandler _, MemoryCache cache) = Create();

        TokenPoolsResult result = await reader.GetAsync(Mint);

        Assert.Equal(TokenPoolsStatus.Ok, result.Status);
        Assert.False(result.IsFallback);
        Assert.Equal("PoolBig,PoolSmall,PoolBroken", string.Join(",", result.Pools.Select(p => p.Address)));
        Assert.Equal(250_000, result.Pools[0].ReserveUsd);
        Assert.Equal(90_000, result.Pools[0].Volume24hUsd);
        Assert.Null(result.Pools[2].ReserveUsd);
        Assert.Null(result.Pools[2].PriceUsd);
        Assert.Equal(new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc), result.FetchedAtUtc);
    }

    [Fact]
    public async Task A_second_view_within_ten_minutes_costs_no_call()
    {
        (TokenPoolsReader reader, SwitchableHandler handler, MemoryCache cache) = Create();

        await reader.GetAsync(Mint);
        await reader.GetAsync(Mint);

        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Failure_falls_back_to_the_last_good_result()
    {
        (TokenPoolsReader reader, SwitchableHandler handler, MemoryCache cache) = Create();
        await reader.GetAsync(Mint);

        // The fresh entry expires; the next call fails.
        cache.Remove("token-pools:fresh:" + Mint);
        handler.Status = HttpStatusCode.InternalServerError;

        TokenPoolsResult result = await reader.GetAsync(Mint);

        Assert.Equal(2, handler.Calls);
        Assert.Equal(TokenPoolsStatus.Ok, result.Status);
        Assert.True(result.IsFallback);
        Assert.Equal(3, result.Pools.Count);
    }

    [Fact]
    public async Task Failure_without_an_earlier_result_is_unavailable_not_an_exception()
    {
        (TokenPoolsReader reader, SwitchableHandler handler, MemoryCache cache) = Create();
        handler.Status = HttpStatusCode.InternalServerError;

        TokenPoolsResult result = await reader.GetAsync(Mint);

        Assert.Equal(TokenPoolsStatus.Unavailable, result.Status);
        Assert.Empty(result.Pools);
        Assert.Null(result.FetchedAtUtc);
    }

    [Fact]
    public async Task Without_an_api_key_the_api_is_not_called()
    {
        (TokenPoolsReader reader, SwitchableHandler handler, MemoryCache cache) = Create(apiKey: null);

        TokenPoolsResult result = await reader.GetAsync(Mint);

        Assert.Equal(TokenPoolsStatus.NotConfigured, result.Status);
        Assert.Equal(0, handler.Calls);
    }
}
