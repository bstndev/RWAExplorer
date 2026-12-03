using System.Globalization;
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
              sync [catalog|market|history|all]     Run sync jobs now (default: all), then exit.
              seed export [--out <path>]           Export the pre-filled database shipped with the app.
            """);
        return 2;
    }
}
