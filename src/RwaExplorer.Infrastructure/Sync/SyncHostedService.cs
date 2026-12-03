using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// Scheduler: every tick, runs each job in <see cref="SyncRunner.JobOrder"/> if it is due.
/// It never forces a run: a fresh start only syncs what is actually due according to the database.
/// </summary>
public sealed class SyncHostedService : BackgroundService
{
    private readonly SyncRunner _runner;
    private readonly IOptions<SyncOptions> _options;
    private readonly TimeProvider _time;
    private readonly ILogger<SyncHostedService> _logger;

    public SyncHostedService(
        SyncRunner runner,
        IOptions<SyncOptions> options,
        TimeProvider time,
        ILogger<SyncHostedService> logger)
    {
        _runner = runner;
        _options = options;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        SyncOptions o = _options.Value;
        if (!o.Enabled)
        {
            _logger.LogInformation("Background sync disabled (Sync:Enabled=false). Use POST /admin/sync/catalog or /admin/sync/market to run a job.");
            return;
        }

        TimeSpan tick = TimeSpan.FromSeconds(Math.Max(o.SchedulerTickSeconds, 5));
        using var timer = new PeriodicTimer(tick, _time);
        do
        {
            foreach (string job in SyncRunner.JobOrder)
            {
                try
                {
                    await _runner.RunIfDueAsync(job, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // Never let the scheduler die: a failing job is retried after its backoff.
                    _logger.LogError(ex, "Scheduler error while running {Job}", job);
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
