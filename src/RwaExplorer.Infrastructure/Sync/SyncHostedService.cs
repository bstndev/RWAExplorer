using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// Scheduler: every tick, runs each job in <see cref="SyncRunner.JobOrder"/> if it is due.
/// It never forces a run: a fresh start only syncs what is actually due according to the database.
/// </summary>
public sealed class SyncHostedService(
    SyncRunner runner,
    IOptions<SyncOptions> options,
    TimeProvider time,
    ILogger<SyncHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.Enabled)
        {
            logger.LogInformation("Background sync disabled (Sync:Enabled=false). Use POST /admin/sync/catalog or /admin/sync/market to run a job.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(o.SchedulerTickSeconds, 5)), time);
        do
        {
            foreach (var job in SyncRunner.JobOrder)
            {
                try
                {
                    await runner.RunIfDueAsync(job, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Never let the scheduler die: a failing job is retried after its backoff.
                    logger.LogError(ex, "Scheduler error while running {Job}", job);
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
