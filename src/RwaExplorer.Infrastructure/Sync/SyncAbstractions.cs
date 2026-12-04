namespace RwaExplorer.Infrastructure.Sync;

/// <summary>Configuration section "Sync".</summary>
public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>
    /// Runs the periodic scheduler. Off by default (development and published app run on the shipped database);
    /// the production server turns it on with Sync__Enabled=true. Jobs can always be run with the
    /// `sync` command line or POST /admin/sync/{job}.
    /// </summary>
    public bool Enabled { get; set; }

    public int CatalogIntervalHours { get; set; } = 24;

    public int MarketIntervalMinutes { get; set; } = 60;

    /// <summary>
    /// Max <c>/rwas/{id}</c> calls per catalog run, spent on finding the RWA of new Solana mints (the first run needs
    /// ≈ 1,100). Null: 50 on Demo, no limit on Pro. Mints left without RWA are retried on the next run.
    /// </summary>
    public int? CatalogMaxRwas { get; set; }

    /// <summary>How often the scheduler checks whether a job is due.</summary>
    public int SchedulerTickSeconds { get; set; } = 60;

    /// <summary>After a failure, wait this long before retrying (avoids hammering the API on a persistent error).</summary>
    public int FailureBackoffMinutes { get; set; } = 15;

    /// <summary>Tokens not seen by the catalog for this long are no longer refreshed by the market job.</summary>
    public int TokenStaleDays { get; set; } = 7;
}

/// <summary>A background synchronization job. Implementations are scoped (they use the DbContext).</summary>
public interface ISyncJob
{
    string Name { get; }

    TimeSpan Interval { get; }

    Task<SyncJobResult> RunAsync(CancellationToken ct);
}

/// <param name="ItemCount">Items written (tokens, snapshots…).</param>
/// <param name="Message">Human-readable summary for the journal.</param>
/// <param name="Completed">False when the job could not do its work yet (e.g. no catalog): not recorded as a success.</param>
public sealed record SyncJobResult(int ItemCount, string? Message = null, bool Completed = true)
{
    public static SyncJobResult NotReady(string message)
    {
        return new SyncJobResult(0, message, Completed: false);
    }
}

public enum SyncRunStatus
{
    Succeeded,
    Failed,
    NotDue,
    NotReady,
    Busy,
    UnknownJob,
}

public sealed record SyncRunOutcome(
    string Job,
    SyncRunStatus Status,
    int ItemCount = 0,
    int ApiCalls = 0,
    long DurationMs = 0,
    string? Message = null,
    DateTime? NextDueUtc = null);
