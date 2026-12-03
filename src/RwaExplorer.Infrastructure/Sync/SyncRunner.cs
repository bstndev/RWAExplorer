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
public sealed class SyncRunner : IDisposable
{
    private const int MaxMessageLength = 2000;

    private readonly IServiceScopeFactory _scopes;
    private readonly CoinGeckoCallCounter _callCounter;
    private readonly TimeProvider _time;
    private readonly IOptions<SyncOptions> _options;
    private readonly ILogger<SyncRunner> _logger;
    private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

    public SyncRunner(
        IServiceScopeFactory scopes,
        CoinGeckoCallCounter callCounter,
        TimeProvider time,
        IOptions<SyncOptions> options,
        ILogger<SyncRunner> logger)
    {
        _scopes = scopes;
        _callCounter = callCounter;
        _time = time;
        _options = options;
        _logger = logger;
    }

    /// <summary>Scheduler order: the catalog feeds the market job, whose snapshots feed the history job.</summary>
    public static IReadOnlyList<string> JobOrder { get; } = new[] { CatalogSyncJob.JobName, MarketSyncJob.JobName, HistorySyncJob.JobName };

    public Task<SyncRunOutcome> RunIfDueAsync(string jobName, CancellationToken ct)
    {
        return RunAsync(jobName, force: false, ct);
    }

    /// <summary>Runs the job now, whether due or not (manual trigger).</summary>
    public Task<SyncRunOutcome> RunNowAsync(string jobName, CancellationToken ct)
    {
        return RunAsync(jobName, force: true, ct);
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private async Task<SyncRunOutcome> RunAsync(string jobName, bool force, CancellationToken ct)
    {
        bool entered = await _gate.WaitAsync(TimeSpan.Zero, ct).ConfigureAwait(false);
        if (!entered)
        {
            return new SyncRunOutcome(jobName, SyncRunStatus.Busy, Message: "Another sync job is running.");
        }

        try
        {
            await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
            ISyncJob? job = scope.ServiceProvider.GetServices<ISyncJob>().FirstOrDefault(j => j.Name == jobName);
            if (job == null)
            {
                return new SyncRunOutcome(jobName, SyncRunStatus.UnknownJob, Message: $"Unknown job '{jobName}'.");
            }

            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            SyncState? state = await db.SyncStates.FindAsync(new object[] { jobName }, ct).ConfigureAwait(false);
            DateTime now = _time.GetUtcNow().UtcDateTime;

            if (!force)
            {
                DateTime? nextDue = NextDue(state, job.Interval);
                if (nextDue != null && nextDue.Value > now)
                {
                    return new SyncRunOutcome(jobName, SyncRunStatus.NotDue, NextDueUtc: nextDue);
                }
            }

            if (state == null)
            {
                state = new SyncState { JobName = jobName };
                db.SyncStates.Add(state);
            }

            state.LastStartedAtUtc = now;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);

            long callsBefore = _callCounter.Total;
            var stopwatch = Stopwatch.StartNew();
            SyncRunOutcome outcome;
            try
            {
                _logger.LogInformation("Sync job {Job} started{Forced}", jobName, force ? " (manual)" : "");
                SyncJobResult result = await job.RunAsync(ct).ConfigureAwait(false);
                SyncRunStatus status = result.Completed ? SyncRunStatus.Succeeded : SyncRunStatus.NotReady;
                outcome = new SyncRunOutcome(jobName, status, result.ItemCount, Message: result.Message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Sync job {Job} failed", jobName);
                outcome = new SyncRunOutcome(jobName, SyncRunStatus.Failed, Message: ex.Message);
            }

            stopwatch.Stop();
            outcome = outcome with
            {
                ApiCalls = (int)(_callCounter.Total - callsBefore),
                DurationMs = stopwatch.ElapsedMilliseconds,
            };

            // Record the state with a fresh context: the job's context may hold failed changes.
            await RecordAsync(outcome, ct).ConfigureAwait(false);
            _logger.LogInformation("Sync job {Job}: {Status} — {Items} items, {Calls} API calls, {Ms} ms. {Message}",
                jobName, outcome.Status, outcome.ItemCount, outcome.ApiCalls, outcome.DurationMs, outcome.Message);
            return outcome;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// When the job is due next: the later of "last success + interval" and "last failure + backoff"
    /// (the failure counts only if it is more recent than the last success). Null when the job never ran.
    /// </summary>
    private DateTime? NextDue(SyncState? state, TimeSpan interval)
    {
        if (state == null)
        {
            return null;
        }

        DateTime? afterSuccess = null;
        if (state.LastSucceededAtUtc != null)
        {
            afterSuccess = state.LastSucceededAtUtc.Value.Add(interval);
        }

        DateTime? afterFailure = null;
        if (state.LastFailedAtUtc != null)
        {
            DateTime failed = state.LastFailedAtUtc.Value;
            bool failureIsLatest = state.LastSucceededAtUtc == null || failed > state.LastSucceededAtUtc.Value;
            if (failureIsLatest)
            {
                afterFailure = failed.AddMinutes(_options.Value.FailureBackoffMinutes);
            }
        }

        if (afterSuccess == null)
        {
            return afterFailure;
        }

        if (afterFailure == null)
        {
            return afterSuccess;
        }

        if (afterSuccess.Value > afterFailure.Value)
        {
            return afterSuccess;
        }

        return afterFailure;
    }

    private async Task RecordAsync(SyncRunOutcome outcome, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        SyncState? state = await db.SyncStates.FindAsync(new object[] { outcome.Job }, ct).ConfigureAwait(false);
        if (state == null)
        {
            return;
        }

        DateTime now = _time.GetUtcNow().UtcDateTime;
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

        string? message = outcome.Message;
        if (message != null && message.Length > MaxMessageLength)
        {
            message = message.Substring(0, MaxMessageLength);
        }

        state.LastMessage = message;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
