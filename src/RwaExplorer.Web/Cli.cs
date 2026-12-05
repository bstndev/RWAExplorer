using System.Globalization;
using RwaExplorer.Infrastructure.Depth;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Web;

/// <summary>
/// Command-line mode: runs a task and exits, without starting the web server.
/// <code>
/// dotnet run --project src/RwaExplorer.Web -- sync catalog|market|all
/// dotnet run --project src/RwaExplorer.Web -- sync depth
/// dotnet run --project src/RwaExplorer.Web -- seed export [--out seed/rwaexplorer.seed.db]
/// </code>
/// </summary>
internal static class Cli
{
    public static bool IsCommand(string[] args)
    {
        if (args.Length == 0)
        {
            return false;
        }

        return args[0] == "sync" || args[0] == "seed";
    }

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, string seedPath)
    {
        try
        {
            if (args.Length >= 1 && args[0] == "sync")
            {
                string[] rest = args.Skip(1).ToArray();
                return await SyncAsync(services, rest);
            }

            if (args.Length >= 2 && args[0] == "seed" && args[1] == "export")
            {
                string[] rest = args.Skip(2).ToArray();
                return await ExportSeedAsync(services, rest, seedPath);
            }

            return Usage();
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
    }

    private static async Task<int> SyncAsync(IServiceProvider services, string[] rest)
    {
        string target = rest.FirstOrDefault() ?? "all";
        if (target == "depth")
        {
            return await SyncDepthAsync(services);
        }

        IReadOnlyList<string> jobs;
        if (target == "all")
        {
            jobs = SyncRunner.JobOrder;
        }
        else
        {
            jobs = new[] { target };
        }

        SyncRunner runner = services.GetRequiredService<SyncRunner>();

        int exitCode = 0;
        foreach (string job in jobs)
        {
            Console.WriteLine($"→ {job}…");
            SyncRunOutcome outcome = await runner.RunNowAsync(job, CancellationToken.None);
            Console.WriteLine($"  {outcome.Status}: {outcome.ItemCount} items, {outcome.ApiCalls} API calls, {outcome.DurationMs / 1000.0:0.0} s. {outcome.Message}");
            if (outcome.Status == SyncRunStatus.Failed || outcome.Status == SyncRunStatus.UnknownJob)
            {
                exitCode = 1;
            }
        }

        return exitCode;
    }

    /// <summary>
    /// Fetches the ±2 % depth of every RWA with DEX liquidity, so that the shipped database holds it. Depth is not a
    /// sync job (pages refresh it on demand), so <c>sync all</c> leaves it out. Needs a paid plan; works with the
    /// scheduler off. Depth younger than its maximum age is kept, so a rerun only fetches what is missing or old.
    /// </summary>
    private static async Task<int> SyncDepthAsync(IServiceProvider services)
    {
        DepthService depth = services.GetRequiredService<DepthService>();
        IReadOnlyList<string> rwaIds = await depth.GetLiquidRwaIdsAsync(CancellationToken.None);
        Console.WriteLine($"→ depth… {rwaIds.Count} RWAs with DEX liquidity");

        var counts = new Dictionary<DepthRefreshOutcome, int>();
        foreach (DepthRefreshOutcome value in Enum.GetValues<DepthRefreshOutcome>())
        {
            counts[value] = 0;
        }

        var started = System.Diagnostics.Stopwatch.StartNew();
        foreach (string rwaId in rwaIds)
        {
            DepthRefreshOutcome outcome = await depth.RefreshAsync(rwaId, CancellationToken.None);
            counts[outcome]++;
            if (outcome == DepthRefreshOutcome.Failed)
            {
                Console.WriteLine($"  {rwaId}: failed");
            }
        }

        Console.WriteLine(
            $"  {counts[DepthRefreshOutcome.Refreshed]} refreshed, {counts[DepthRefreshOutcome.Fresh]} already fresh, "
            + $"{counts[DepthRefreshOutcome.Skipped]} skipped, {counts[DepthRefreshOutcome.Failed]} failed, "
            + $"{started.Elapsed.TotalSeconds:0.0} s.");
        if (rwaIds.Count > 0 && counts[DepthRefreshOutcome.Skipped] == rwaIds.Count)
        {
            Console.WriteLine("  Nothing fetched: depth needs CoinGecko__Plan=Pro and an API key.");
        }

        if (counts[DepthRefreshOutcome.Failed] > 0)
        {
            return 1;
        }

        return 0;
    }

    private static async Task<int> ExportSeedAsync(IServiceProvider services, string[] rest, string seedPath)
    {
        string output = seedPath;
        int outIndex = Array.IndexOf(rest, "--out");
        if (outIndex >= 0 && outIndex + 1 < rest.Length)
        {
            output = rest[outIndex + 1];
        }

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        SeedExportResult result = await SeedExporter.ExportAsync(db, output);
        Console.WriteLine($"Seed exported: {result.Path}");

        string asOf = "n/a (no snapshot)";
        if (result.DataAsOfUtc != null)
        {
            asOf = result.DataAsOfUtc.Value.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        }

        Console.WriteLine($"  {result.SizeBytes / 1024.0 / 1024.0:0.00} MB, {result.SnapshotsKept} snapshots kept ({result.SnapshotsRemoved} thinned), data as of {asOf}");
        Console.WriteLine("  Ship it once, before submission: git add -f " + output);
        return 0;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            Usage:
              sync [catalog|market|all]             Run sync jobs now (default: all), then exit.
              sync depth                           Fetch the ±2% depth of the RWAs with DEX liquidity (paid plan).
              seed export [--out <path>]           Export the pre-filled database shipped with the app.
            """);
        return 2;
    }
}
