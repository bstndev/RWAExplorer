using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RwaExplorer.Infrastructure;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// COINGECKO_HACKATHON_API_KEY / COINGECKO_HACKATHON_PLAN → "CoinGecko" section.
builder.Configuration.ApplyCoinGeckoEnvironmentAliases();

builder.Services.AddControllersWithViews();
builder.Services.AddRwaExplorerInfrastructure(builder.Configuration);

// Behind Nginx in production: trust X-Forwarded-For / X-Forwarded-Proto.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await DatabaseInitializer.InitializeAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>());
}

var coinGecko = app.Services.GetRequiredService<IOptions<CoinGeckoOptions>>().Value;
if (string.IsNullOrWhiteSpace(coinGecko.ApiKey))
{
    app.Logger.LogWarning(
        "No CoinGecko API key configured. Set {EnvVar} (see .env.example). Onchain endpoints will fail without a key.",
        DependencyInjection.ApiKeyEnvVar);
}
app.Logger.LogInformation("CoinGecko plan: {Plan}, throttle: {Rpm} req/min", coinGecko.Plan, coinGecko.EffectiveRequestsPerMinute);

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();

app.MapStaticAssets();

// Liveness + configuration check. "?api=true" also pings CoinGecko (costs one API call).
app.MapGet("/health", async (AppDbContext db, ICoinGeckoClient client, bool? api, CancellationToken ct) =>
{
    var database = await db.Database.CanConnectAsync(ct);
    bool? coinGeckoReachable = null;
    if (api == true)
    {
        try
        {
            coinGeckoReachable = await client.PingAsync(ct);
        }
        catch (CoinGeckoException)
        {
            coinGeckoReachable = false;
        }
        catch (HttpRequestException)
        {
            coinGeckoReachable = false;
        }
    }

    return Results.Ok(new
    {
        status = database ? "ok" : "degraded",
        plan = client.Plan.ToString(),
        apiKeyConfigured = !string.IsNullOrWhiteSpace(coinGecko.ApiKey),
        database,
        tokens = database ? await db.Tokens.CountAsync(ct) : (int?)null,
        coinGeckoReachable,
        utc = DateTime.UtcNow,
    });
});

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program;
