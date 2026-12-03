using System.Text.Json;
using System.Text.Json.Serialization;

namespace RwaExplorer.Infrastructure.CoinGecko;

/// <summary>JSON settings matching CoinGecko payloads: snake_case, and numbers that onchain endpoints send as strings.</summary>
public static class CoinGeckoJson
{
    public static JsonSerializerOptions Options { get; } = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
}
