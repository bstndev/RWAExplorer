using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;

namespace RwaExplorer.Infrastructure.Sync;

/// <summary>
/// Runs sync jobs one at a time (SQLite has a single writer) and records their state in <see cref="SyncState"/>.
/// A job is due when it never succeeded or its last success is older than its interval — so restarting the app
/// does not trigger any API call by itself. After a failure the job waits <see cref="SyncOptions.FailureBackoffMinutes"/>.
/// </summary>
public sealed class SyncRunner(
    IServiceScopeFactory scopes,
    CoinGeckoCallCounter callCounter,
    TimeProvider time,
    IOptions<SyncOptions> options,
    ILogger<SyncRunner> logger) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Scheduler order: the catalog feeds the market job, whose snapshots feed the history job.</summary>
    public static IReadOnlyList<string> JobOrder { get; } = [CatalogSyncJob.JobName, MarketSyncJob.JobName, HistorySyncJob.JobName];

    public Task<SyncRunOutcome> RunIfDueAsync(string jobName, CancellationToken ct) => RunAsync(jobName, force: false, ct);

    /// <summary>Runs the job now, whether due or not (manual trigger).</summary>
    public Task<SyncRunOutcome> RunNowAsync(string jobName, CancellationToken ct) => RunAsync(jobName, force: true, ct);

    public void Dispose() => _gate.Dispose();

    private async Task<SyncRunOutcome> RunAsync(string jobName, bool force, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(TimeSpan.Zero, ct).ConfigureAwait(false))
        {
            return new(jobName, SyncRunStatus.Busy, Message: "Another sync job is running.");
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var job = scope.ServiceProvider.GetServices<ISyncJob>().FirstOrDefault(j => j.Name == jobName);
            if (job is null)
            {
                return new(jobName, SyncRunStatus.UnknownJob, Message: $"Unknown job '{jobName}'.");
            }

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var state = await db.SyncStates.FindAsync([jobName], ct).ConfigureAwait(false);
            var now = time.GetUtcNow().UtcDateTime;

            if (!force && NextDue(state, job.Interval) is { } nextDue && nextDue > now)
            {
                return new(jobName, SyncRunStatus.NotDue, NextDueUtc: nextDue);
            }

            if (state is null)
            {
                state = new SyncState { JobName = jobName };
                db.SyncStates.Add(state);
            }

            state.LastStartedAtUtc = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);

            var callsBefore = callCounter.Total;
            var stopwatch = Stopwatch.StartNew();
            SyncRunOutcome outcome;
            try
            {
                logger.LogInformation("Sync job {Job} started{Forced}", jobName, force ? " (manual)" : "");
                var result = await job.RunAsync(ct).ConfigureAwait(false);
                outcome = new(jobName, result.Completed ? SyncRunStatus.Succeeded : SyncRunStatus.NotReady,
                    result.ItemCount, Message: result.Message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sync job {Job} failed", jobName);
                outcome = new(jobName, SyncRunStatus.Failed, Message: ex.Message);
            }

            stopwatch.Stop();
            outcome = outcome with
            {
                ApiCalls = (int)(callCounter.Total - callsBefore),
                DurationMs = stopwatch.ElapsedMilliseconds,
            };

            // Record the state with a fresh context: the job's context may hold failed changes.
            await RecordAsync(outcome, ct).ConfigureAwait(false);
            logger.LogInformation("Sync job {Job}: {Status} — {Items} items, {Calls} API calls, {Ms} ms. {Message}",
                jobName, outcome.Status, outcome.ItemCount, outcome.ApiCalls, outcome.DurationMs, outcome.Message);
            return outcome;
        }
        finally
        {
            _gate.Release();
        }
    }

    private DateTime? NextDue(SyncState? state, TimeSpan interval)
    {
        if (state is null)
        {
            return null;
        }

        var lastFailureIsLatest = state.LastFailedAtUtc is { } failed && (state.LastSucceededAtUtc is null || failed > state.LastSucceededAtUtc);
        var afterFailure = lastFailureIsLatest ? state.LastFailedAtUtc!.Value.AddMinutes(options.Value.FailureBackoffMinutes) : (DateTime?)null;
        var afterSuccess = state.LastSucceededAtUtc?.Add(interval);

        return (afterSuccess, afterFailure) switch
        {
            (null, null) => null,
            ({ } s, null) => s,
            (null, { } f) => f,
            ({ } s, { } f) => s > f ? s : f,
        };
    }

    private async Task RecordAsync(SyncRunOutcome outcome, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var state = await db.SyncStates.FindAsync([outcome.Job], ct).ConfigureAwait(false);
        if (state is null)
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        switch (outcome.Status)
        {
            case SyncRunStatus.Succeeded:
                state.LastSucceededAtUtc = now;
                break;
            case SyncRunStatus.Failed:
                state.LastFailedAtUtc = now;
                break;
        }

        state.LastDurationMs = outcome.DurationMs;
        state.LastApiCalls = outcome.ApiCalls;
        state.LastItemCount = outcome.ItemCount;
        state.LastMessage = outcome.Message is { Length: > 2000 } m ? m[..2000] : outcome.Message;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
