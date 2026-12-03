using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Web;

/// <summary>
/// Command-line mode: runs a task and exits, without starting the web server.
/// <code>
/// dotnet run --project src/RwaExplorer.Web -- sync catalog|market|history|all
/// dotnet run --project src/RwaExplorer.Web -- seed export [--out seed/rwaexplorer.seed.db]
/// </code>
/// </summary>
internal static class Cli
{
    public static bool IsCommand(string[] args) => args.Length > 0 && args[0] is "sync" or "seed";

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, string seedPath)
    {
        try
        {
            return args switch
            {
                ["sync", .. var rest] => await SyncAsync(services, rest),
                ["seed", "export", .. var rest] => await ExportSeedAsync(services, rest, seedPath),
                _ => Usage(),
            };
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
    }

    private static async Task<int> SyncAsync(IServiceProvider services, string[] rest)
    {
        var target = rest.FirstOrDefault() ?? "all";
        var jobs = target == "all" ? SyncRunner.JobOrder : [target];
        var runner = services.GetRequiredService<SyncRunner>();

        var exitCode = 0;
        foreach (var job in jobs)
        {
            Console.WriteLine($"→ {job}…");
            var outcome = await runner.RunNowAsync(job, CancellationToken.None);
            Console.WriteLine($"  {outcome.Status}: {outcome.ItemCount} items, {outcome.ApiCalls} API calls, {outcome.DurationMs / 1000.0:0.0} s. {outcome.Message}");
            if (outcome.Status is SyncRunStatus.Failed or SyncRunStatus.UnknownJob)
            {
                exitCode = 1;
            }
        }

        return exitCode;
    }

    private static async Task<int> ExportSeedAsync(IServiceProvider services, string[] rest, string seedPath)
    {
        var outIndex = Array.IndexOf(rest, "--out");
        var output = outIndex >= 0 && outIndex + 1 < rest.Length ? rest[outIndex + 1] : seedPath;

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var result = await SeedExporter.ExportAsync(db, output);
        Console.WriteLine($"Seed exported: {result.Path}");
        var asOf = result.DataAsOfUtc is { } at ? at.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture) : "n/a (no snapshot)";
        Console.WriteLine($"  {result.SizeBytes / 1024.0 / 1024.0:0.00} MB, {result.SnapshotsKept} snapshots kept ({result.SnapshotsRemoved} thinned), data as of {asOf}");
        Console.WriteLine("  Ship it once, before submission: git add -f " + output);
        return 0;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("""
            Usage:
              sync [catalog|market|history|all]     Run sync jobs now (default: all), then exit.
              seed export [--out <path>]           Export the pre-filled database shipped with the app.
            """);
        return 2;
    }
}
