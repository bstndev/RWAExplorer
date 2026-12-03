namespace RwaExplorer.Infrastructure.CoinGecko;

/// <summary>CoinGecko API plan. Demo = free key (api.coingecko.com); Pro = any paid plan (Analyst, Lite, Pro…).</summary>
public enum CoinGeckoPlan
{
    Demo = 0,
    Pro = 1,
}

/// <summary>
/// Configuration section "CoinGecko". The key can also come from the
/// COINGECKO_HACKATHON_API_KEY / COINGECKO_HACKATHON_PLAN environment variables.
/// </summary>
public sealed class CoinGeckoOptions
{
    public const string SectionName = "CoinGecko";

    public CoinGeckoPlan Plan { get; set; } = CoinGeckoPlan.Demo;

    /// <summary>API key. Never logged, never sent to the browser.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Optional base URL override (tests, proxies). Defaults depend on <see cref="Plan"/>.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>Client-side throttle. Defaults: Demo 25/min, Pro 400/min (Analyst allows 500).</summary>
    public int? MaxRequestsPerMinute { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    public Uri EffectiveBaseUrl
    {
        get
        {
            string baseUrl = BaseUrl ?? DefaultBaseUrl;
            return new Uri(baseUrl.TrimEnd('/') + "/");
        }
    }

    public string ApiKeyHeader
    {
        get { return Plan == CoinGeckoPlan.Pro ? "x-cg-pro-api-key" : "x-cg-demo-api-key"; }
    }

    public int EffectiveRequestsPerMinute
    {
        get
        {
            if (MaxRequestsPerMinute != null)
            {
                return MaxRequestsPerMinute.Value;
            }

            return Plan == CoinGeckoPlan.Pro ? 400 : 25;
        }
    }

    /// <summary>Max addresses per onchain multi-token call (Analyst+: 50, otherwise 30).</summary>
    public int OnchainBatchSize
    {
        get { return Plan == CoinGeckoPlan.Pro ? 50 : 30; }
    }

    private string DefaultBaseUrl
    {
        get { return Plan == CoinGeckoPlan.Pro ? "https://pro-api.coingecko.com/api/v3" : "https://api.coingecko.com/api/v3"; }
    }
}
