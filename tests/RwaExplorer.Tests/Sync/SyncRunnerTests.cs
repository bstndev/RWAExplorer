using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RwaExplorer.Core.Domain;
using RwaExplorer.Infrastructure.CoinGecko;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Infrastructure.Sync;

namespace RwaExplorer.Tests.Sync;

public sealed class SyncRunnerTests : IAsyncLifetime
{
    private readonly ManualTimeProvider _time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero));
    private readonly FakeJob _job = new FakeJob();
    private TestDatabase _database = null!;
    private ServiceProvider _services = null!;
    private SyncRunner _runner = null!;

    public async Task InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseSqlite(_database.Connection))
            .AddScoped<ISyncJob>(provider => _job)
            .BuildServiceProvider();
        _runner = new SyncRunner(
            _services.GetRequiredService<IServiceScopeFactory>(),
            new CoinGeckoCallCounter(),
            _time,
            Options.Create(new SyncOptions { FailureBackoffMinutes = 15 }),
            NullLogger<SyncRunner>.Instance);
    }

    public async Task DisposeAsync()
    {
        _runner.Dispose();
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task A_job_that_never_ran_is_due()
    {
        SyncRunOutcome outcome = await _runner.RunIfDueAsync("fake", default);

        Assert.Equal(SyncRunStatus.Succeeded, outcome.Status);
        Assert.Equal(1, _job.Runs);
    }

    [Fact]
    public async Task Restarting_within_the_interval_does_not_run_the_job_again()
    {
        await _runner.RunIfDueAsync("fake", default);
        _time.Advance(TimeSpan.FromMinutes(14));

        SyncRunOutcome outcome = await _runner.RunIfDueAsync("fake", default);

        Assert.Equal(SyncRunStatus.NotDue, outcome.Status);
        Assert.Equal(_time.Now.UtcDateTime.AddMinutes(1), outcome.NextDueUtc);
        Assert.Equal(1, _job.Runs);
    }

    [Fact]
    public async Task The_job_runs_again_once_the_interval_has_elapsed()
    {
        await _runner.RunIfDueAsync("fake", default);
        _time.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal(SyncRunStatus.Succeeded, (await _runner.RunIfDueAsync("fake", default)).Status);
        Assert.Equal(2, _job.Runs);
    }

    [Fact]
    public async Task Manual_run_ignores_the_schedule()
    {
        await _runner.RunIfDueAsync("fake", default);

        Assert.Equal(SyncRunStatus.Succeeded, (await _runner.RunNowAsync("fake", default)).Status);
        Assert.Equal(2, _job.Runs);
    }

    [Fact]
    public async Task A_failure_is_recorded_and_retried_only_after_the_backoff()
    {
        _job.Behaviour = () => throw new CoinGeckoException("API down");

        SyncRunOutcome failed = await _runner.RunIfDueAsync("fake", default);
        _time.Advance(TimeSpan.FromMinutes(10));
        SyncRunOutcome tooEarly = await _runner.RunIfDueAsync("fake", default);
        _time.Advance(TimeSpan.FromMinutes(5));
        _job.Behaviour = () => new SyncJobResult(3, "recovered");
        SyncRunOutcome retried = await _runner.RunIfDueAsync("fake", default);

        Assert.Equal(SyncRunStatus.Failed, failed.Status);
        Assert.Equal("API down", failed.Message);
        Assert.Equal(SyncRunStatus.NotDue, tooEarly.Status);
        Assert.Equal(SyncRunStatus.Succeeded, retried.Status);
        Assert.Equal(2, _job.Runs);

        await using AppDbContext db = _database.NewContext();
        SyncState state = await db.SyncStates.SingleAsync();
        Assert.NotNull(state.LastFailedAtUtc);
        Assert.Equal(_time.Now.UtcDateTime, state.LastSucceededAtUtc);
        Assert.Equal(3, state.LastItemCount);
        Assert.Equal("recovered", state.LastMessage);
    }

    [Fact]
    public async Task A_not_ready_result_is_not_a_success()
    {
        _job.Behaviour = () => SyncJobResult.NotReady("no catalog yet");

        SyncRunOutcome first = await _runner.RunIfDueAsync("fake", default);
        SyncRunOutcome second = await _runner.RunIfDueAsync("fake", default);

        Assert.Equal(SyncRunStatus.NotReady, first.Status);
        Assert.Equal(SyncRunStatus.NotReady, second.Status); // still due: runs as soon as the catalog exists
        Assert.Equal(2, _job.Runs);
    }

    [Fact]
    public async Task Unknown_job()
    {
        Assert.Equal(SyncRunStatus.UnknownJob, (await _runner.RunNowAsync("nope", default)).Status);
    }
}
