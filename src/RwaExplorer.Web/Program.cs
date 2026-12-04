using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;
using RwaExplorer.Web;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// COINGECKO_HACKATHON_API_KEY / COINGECKO_HACKATHON_PLAN → "CoinGecko" section.
builder.Configuration.ApplyCoinGeckoEnvironmentAliases();

builder.Services.AddControllersWithViews();
builder.Services.AddMemoryCache();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddRwaExplorerInfrastructure(builder.Configuration);

// Daily read of the market ("This week on Solana") and its share image, both computed on demand from the snapshots.
builder.Services.AddScoped<RwaExplorer.Web.Pulse.PulseService>();
builder.Services.AddSingleton(new RwaExplorer.Web.Og.OgImageStore(
    builder.Configuration[RwaExplorer.Web.Og.OgImageStore.DirectoryKey]
    ?? RwaExplorer.Web.Og.OgImageStore.DefaultDirectory(builder.Configuration.GetConnectionString("Default"))));

// Wallet page: public sample wallets for the "Try with a sample wallet" button (none by default).
builder.Services.Configure<RwaExplorer.Web.Models.WalletOptions>(
    builder.Configuration.GetSection(RwaExplorer.Web.Models.WalletOptions.SectionName));

// Behind Nginx in production: trust X-Forwarded-For / X-Forwarded-Proto.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

WebApplication app = builder.Build();

// Database: copy the shipped pre-filled database if none exists, back up, apply migrations.
string seedPath = app.Configuration["Database:SeedPath"] ?? DatabaseInitializer.DefaultSeedPath;
await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
{
    AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DatabaseInitializer.InitializeAsync(db, seedPath, app.Logger);
}

// Command-line mode (sync / seed export): run and exit without starting the web server.
if (Cli.IsCommand(args))
{
    return await Cli.RunAsync(app.Services, args, seedPath);
}

CoinGeckoOptions coinGecko = app.Services.GetRequiredService<IOptions<CoinGeckoOptions>>().Value;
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
    bool database = await db.Database.CanConnectAsync(ct);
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

    int? tokens = null;
    int? snapshots = null;
    List<SyncState>? sync = null;
    if (database)
    {
        tokens = await db.Tokens.CountAsync(ct);
        snapshots = await db.TokenSnapshots.CountAsync(ct);
        sync = await db.SyncStates.AsNoTracking().OrderBy(s => s.JobName).ToListAsync(ct);
    }

    return Results.Ok(new
    {
        status = database ? "ok" : "degraded",
        plan = client.Plan.ToString(),
        apiKeyConfigured = !string.IsNullOrWhiteSpace(coinGecko.ApiKey),
        database,
        tokens,
        snapshots,
        sync,
        coinGeckoReachable,
        utc = DateTime.UtcNow,
    });
});

// Manual sync trigger (dev / ops). Disabled unless Admin:Token is configured; token sent in X-Admin-Token.
// The job runs on the application lifetime token, so closing the HTTP client does not abort it halfway.
app.MapPost("/admin/sync/{job}", async (string job, HttpRequest request, SyncRunner runner,
    IConfiguration configuration, IHostApplicationLifetime lifetime) =>
{
    string? expected = configuration["Admin:Token"];
    if (string.IsNullOrWhiteSpace(expected))
    {
        return Results.NotFound();
    }

    // Constant-time comparison: the response time does not reveal how much of the token matched.
    string provided = request.Headers["X-Admin-Token"].ToString();
    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided), Encoding.UTF8.GetBytes(expected)))
    {
        return Results.Unauthorized();
    }

    SyncRunOutcome outcome = await runner.RunNowAsync(job, lifetime.ApplicationStopping);
    if (outcome.Status == SyncRunStatus.UnknownJob)
    {
        return Results.NotFound(outcome);
    }

    if (outcome.Status == SyncRunStatus.Busy)
    {
        return Results.Conflict(outcome);
    }

    return Results.Ok(outcome);
});

// The daily read lives on the dashboard: old report links land there.
app.MapGet("/report/{**rest}", () => Results.Redirect("/"));

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

await app.RunAsync();
return 0;

/// <summary>Exposed for integration tests (WebApplicationFactory).</summary>
public partial class Program
{
}
