using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure.CoinGecko;

namespace RwaExplorer.Tests;

/// <summary>Real CoinGecko responses captured during the data POC (Dec 2026), trimmed.</summary>
internal static class Fixtures
{
    public static string Read(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    }

    public static T Deserialize<T>(string name)
    {
        T? value = JsonSerializer.Deserialize<T>(Read(name), CoinGeckoJson.Options);
        if (value == null)
        {
            throw new InvalidOperationException($"Fixture {name} deserialized to null");
        }

        return value;
    }
}

/// <summary>HttpMessageHandler that records requests and replies with a canned response.</summary>
internal sealed class StubHandler : HttpMessageHandler
{
    private readonly HttpStatusCode _status;
    private readonly string _body;

    public StubHandler(HttpStatusCode status = HttpStatusCode.OK, string body = "[]")
    {
        _status = status;
        _body = body;
    }

    public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        var response = new HttpResponseMessage(_status)
        {
            Content = new StringContent(_body, System.Text.Encoding.UTF8, "application/json"),
        };
        return Task.FromResult(response);
    }
}

internal static class ClientFactory
{
    public static (CoinGeckoClient Client, StubHandler Handler) Create(
        CoinGeckoPlan plan, HttpStatusCode status = HttpStatusCode.OK, string body = "[]", string? apiKey = "test-key")
    {
        var handler = new StubHandler(status, body);
        IOptions<CoinGeckoOptions> options = Options.Create(new CoinGeckoOptions { Plan = plan, ApiKey = apiKey });
        var client = new CoinGeckoClient(new HttpClient(handler), options);
        return (client, handler);
    }
}
