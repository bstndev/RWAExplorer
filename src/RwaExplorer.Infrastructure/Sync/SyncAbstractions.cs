namespace RwaExplorer.Infrastructure.Sync;

/// <summary>Configuration section "Sync".</summary>
public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    /// <summary>Runs the scheduler. Disabled in Development: use POST /admin/sync/{job} instead.</summary>
    public bool Enabled { get; set; } = true;

    public int CatalogIntervalHours { get; set; } = 24;

    public int MarketIntervalMinutes { get; set; } = 15;

    /// <summary>Max RWAs detailed by the catalog job (by tokenized market cap). Null: 50 on Demo, all on Pro.</summary>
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
    public static SyncJobResult NotReady(string message) => new(0, message, Completed: false);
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
