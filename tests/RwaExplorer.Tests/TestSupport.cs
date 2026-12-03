using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Tests;

/// <summary>Real CoinGecko responses captured during the data POC (Dec 2026), trimmed.</summary>
internal static class Fixtures
{
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static T Deserialize<T>(string name) =>
        JsonSerializer.Deserialize<T>(Read(name), CoinGeckoJson.Options)
        ?? throw new InvalidOperationException($"Fixture {name} deserialized to null");
}

/// <summary>HttpMessageHandler that records requests and replies with a canned response.</summary>
internal sealed class StubHandler(HttpStatusCode status = HttpStatusCode.OK, string body = "[]") : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        });
    }
}

internal static class ClientFactory
{
    public static (CoinGeckoClient Client, StubHandler Handler) Create(
        CoinGeckoPlan plan, HttpStatusCode status = HttpStatusCode.OK, string body = "[]", string? apiKey = "test-key")
    {
        var handler = new StubHandler(status, body);
        var options = Options.Create(new CoinGeckoOptions { Plan = plan, ApiKey = apiKey });
        return (new CoinGeckoClient(new HttpClient(handler), options), handler);
    }
}
