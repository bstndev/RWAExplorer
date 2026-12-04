using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;
using RwaExplorer.Infrastructure.Wallet;

namespace RwaExplorer.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Environment variable aliases used by this project (see .env.example).</summary>
    public const string ApiKeyEnvVar = "COINGECKO_HACKATHON_API_KEY";
    public const string PlanEnvVar = "COINGECKO_HACKATHON_PLAN";

    /// <summary>Maps COINGECKO_HACKATHON_* environment variables onto the "CoinGecko" configuration section.</summary>
    public static void ApplyCoinGeckoEnvironmentAliases(this IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? key = Environment.GetEnvironmentVariable(ApiKeyEnvVar);
        if (!string.IsNullOrWhiteSpace(key))
        {
            configuration[$"{CoinGeckoOptions.SectionName}:{nameof(CoinGeckoOptions.ApiKey)}"] = key;
        }

        string? plan = Environment.GetEnvironmentVariable(PlanEnvVar);
        if (!string.IsNullOrWhiteSpace(plan))
        {
            configuration[$"{CoinGeckoOptions.SectionName}:{nameof(CoinGeckoOptions.Plan)}"] = plan;
        }
    }

    public static IServiceCollection AddRwaExplorerInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<CoinGeckoOptions>()
            .Bind(configuration.GetSection(CoinGeckoOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CoinGeckoRateLimiter>();
        services.AddSingleton<CoinGeckoCallCounter>();
        services.AddTransient<RateLimitingHandler>();

        int timeoutSeconds = configuration.GetValue<int?>($"{CoinGeckoOptions.SectionName}:{nameof(CoinGeckoOptions.TimeoutSeconds)}") ?? 30;

        // Order matters: the resilience handler (retries on 429/5xx, honours Retry-After) is the outer
        // handler; the rate limiter is inner, so every attempt consumes a permit.
        IHttpClientBuilder http = services.AddHttpClient<ICoinGeckoClient, CoinGeckoClient>();
        http.AddStandardResilienceHandler(o =>
        {
            o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(timeoutSeconds * 2, 60));
            o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(timeoutSeconds * 4);
            o.Retry.MaxRetryAttempts = 3;
        });
        http.AddHttpMessageHandler<RateLimitingHandler>();

        string connectionString = configuration.GetConnectionString("Default") ?? "Data Source=data/rwaexplorer.db";
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(connectionString));
        services.AddScoped<MarketReader>();

        // Read models for the matrix and the report (database only, no API call)
        services.AddScoped<MatrixReader>();
        services.AddScoped<MarketStateReader>();

        // Token, RWA and issuer pages (database only, except the live pools of a token page, cached 10 min)
        services.AddScoped<CatalogReader>();
        services.AddScoped<Pools.TokenPoolsReader>();

        // Background sync
        services.AddOptions<SyncOptions>().Bind(configuration.GetSection(SyncOptions.SectionName));
        services.AddScoped<ISyncJob, CatalogSyncJob>();
        services.AddScoped<ISyncJob, MarketSyncJob>();
        services.AddSingleton<SyncRunner>();
        services.AddHostedService<SyncHostedService>();

        // Market depth, refreshed on demand by the RWA and token pages (no background job)
        services.AddOptions<DepthOptions>().Bind(configuration.GetSection(DepthOptions.SectionName));
        services.AddSingleton<DepthService>();

        // Wallet exposure: computed on request, cached in memory only (never in the database).
        services.AddMemoryCache();
        services.AddScoped<IWalletReader, WalletReader>();

        return services;
    }
}
