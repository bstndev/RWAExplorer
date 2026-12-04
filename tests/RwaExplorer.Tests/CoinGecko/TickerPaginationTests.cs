using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Tests.CoinGecko;

/// <summary>/rwas/{id}/tickers is paginated (100 per page): the client must read the following pages.</summary>
public class TickerPaginationTests
{
    /// <summary>Replies with the next canned body on each request (the last one is repeated).</summary>
    private sealed class SequenceHandler : HttpMessageHandler
    {
        private readonly IReadOnlyList<string> _bodies;

        public SequenceHandler(IReadOnlyList<string> bodies)
        {
            _bodies = bodies;
        }

        public List<string> Urls { get; } = new List<string>();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            int index = Math.Min(Urls.Count - 1, _bodies.Count - 1);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_bodies[index], Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }

    private const string EmptyPage = """{"name":"Nvidia","tickers":[]}""";

    private static (CoinGeckoClient Client, SequenceHandler Handler) Create(params string[] bodies)
    {
        var handler = new SequenceHandler(bodies);
        IOptions<CoinGeckoOptions> options = Options.Create(new CoinGeckoOptions { Plan = CoinGeckoPlan.Pro, ApiKey = "test-key" });
        return (new CoinGeckoClient(new HttpClient(handler), options), handler);
    }

    /// <summary>The first <paramref name="count"/> tickers of the real nvidia page (100 tickers).</summary>
    private static string NvidiaPage(int count)
    {
        JsonNode root = JsonNode.Parse(Fixtures.Read("rwas-nvidia-tickers.json"))!;
        JsonArray tickers = root["tickers"]!.AsArray();
        while (tickers.Count > count)
        {
            tickers.RemoveAt(tickers.Count - 1);
        }

        return root.ToJsonString();
    }

    [Fact]
    public async Task One_page_asks_for_depth_contract_addresses_and_the_page_number()
    {
        (CoinGeckoClient client, SequenceHandler handler) = Create(Fixtures.Read("rwas-nvidia-tickers.json"));

        RwaTickersDto? page = await client.GetRwaTickersAsync("nvidia", page: 2);

        Assert.Equal(100, page!.Tickers!.Count);
        string url = Assert.Single(handler.Urls);
        Assert.EndsWith("/rwas/nvidia/tickers?depth=true&dex_pair_format=contract_address&page=2", url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_pages_until_an_empty_one()
    {
        string full = Fixtures.Read("rwas-nvidia-tickers.json");
        (CoinGeckoClient client, SequenceHandler handler) = Create(full, EmptyPage);

        IReadOnlyList<TickerDto>? tickers = await client.GetAllRwaTickersAsync("nvidia");

        Assert.Equal(100, tickers!.Count);
        Assert.Equal(2, handler.Urls.Count);
        Assert.EndsWith("page=1", handler.Urls[0], StringComparison.Ordinal);
        Assert.EndsWith("page=2", handler.Urls[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_short_page_is_the_last_one()
    {
        // Real case: nvidia has 182 tickers, 100 on page 1 and 82 on page 2.
        (CoinGeckoClient client, SequenceHandler handler) = Create(Fixtures.Read("rwas-nvidia-tickers.json"), NvidiaPage(82), EmptyPage);

        IReadOnlyList<TickerDto>? tickers = await client.GetAllRwaTickersAsync("nvidia");

        Assert.Equal(182, tickers!.Count);
        Assert.Equal(2, handler.Urls.Count);
    }

    [Fact]
    public async Task Stops_at_the_page_cap()
    {
        // Every page is full: without the cap the loop would never end.
        (CoinGeckoClient client, SequenceHandler handler) = Create(Fixtures.Read("rwas-nvidia-tickers.json"));

        IReadOnlyList<TickerDto>? tickers = await client.GetAllRwaTickersAsync("nvidia");

        Assert.Equal(CoinGeckoClientExtensions.DefaultMaxTickerPages, handler.Urls.Count);
        Assert.Equal(300, tickers!.Count);
        Assert.EndsWith("page=3", handler.Urls[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_rwa_returns_null()
    {
        (CoinGeckoClient client, StubHandler handler) = ClientFactory.Create(CoinGeckoPlan.Pro, HttpStatusCode.NotFound, "{}");

        Assert.Null(await client.GetAllRwaTickersAsync("does-not-exist"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Real_payload_keeps_upper_cased_mints_and_depth_fields()
    {
        RwaTickersDto page = Fixtures.Deserialize<RwaTickersDto>("rwas-nvidia-tickers.json");

        TickerDto raydium = page.Tickers!.First(t => t.Base == "XSC9QVGR1EFVDFGLRVSMKZV3QI45LTBJEUKSPMX9QEH");
        Assert.Equal("Raydium (CLMM)", raydium.Market!.Name);
        Assert.Equal("raydium-clmm", raydium.Market.Identifier);
        Assert.Equal(51272.43, raydium.CostToMoveUpUsd!.Value, 2);
        Assert.Equal(51118.37, raydium.CostToMoveDownUsd!.Value, 2);
        Assert.Equal(5324378, raydium.ConvertedVolume!["usd"]);
        Assert.False(raydium.IsStale);
        Assert.False(raydium.IsAnomaly);
    }
}
