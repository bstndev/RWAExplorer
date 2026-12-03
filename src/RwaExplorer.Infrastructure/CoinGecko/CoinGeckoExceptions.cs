using System.Net;

namespace RwaExplorer.Infrastructure.CoinGecko;

/// <summary>A CoinGecko API call failed.</summary>
public class CoinGeckoException : Exception
{
    public CoinGeckoException(string message, HttpStatusCode? statusCode = null, Exception? inner = null)
        : base(message, inner)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode? StatusCode { get; }
}

/// <summary>
/// The endpoint is not available on the configured plan (CoinGecko error 10005, or a Pro-only
/// endpoint called with a Demo key). The UI should show "requires a paid plan" instead of failing.
/// </summary>
public sealed class PlanRestrictedException : CoinGeckoException
{
    public PlanRestrictedException(string endpoint, CoinGeckoPlan plan, HttpStatusCode? statusCode = null)
        : base($"CoinGecko endpoint '{endpoint}' is not available on the {plan} plan.", statusCode)
    {
        Endpoint = endpoint;
        Plan = plan;
    }

    public string Endpoint { get; }
    public CoinGeckoPlan Plan { get; }
}
