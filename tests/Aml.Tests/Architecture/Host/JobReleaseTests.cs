using Aml.Core.Search;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(JobDispatcher), typeof(JobOutcomeRecorder), typeof(JobStore))]
public sealed class JobReleaseTests : ServiceTestBase
{
    private static FakeCaseInputFiles StoppingWhenRead(CancellationTokenSource stopping) => new(files =>
    {
        var input = TxtCaseReader.ReadFiles(files);
        stopping.Cancel();
        return input;
    });

    [Fact]
    public async Task A_job_released_more_than_the_cap_spends_its_attempts_dead_letters_and_a_rerun_resets_the_count()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        async Task<(int, JobStatus, string?)> ClaimAndRelease()
        {
            Assert.Single(await _jobs.ClaimAsync("a", 1, new(T0, T0.AddMinutes(1)), ct));
            var released = await _jobs.ReleaseAsync(new(new("j1"), "a"), new(MaxReleases: 2, MaxAttempts: 3), T0, ct);
            var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
            Assert.Equal(item.Status, released);
            return (item.AttemptCount, item.Status, item.ErrorCode);
        }
        var outcomes = new List<(int, JobStatus, string?)>();
        for (var i = 0; i < 5; i++) outcomes.Add(await ClaimAndRelease());
        Assert.Equal([(0, JobStatus.Pending, null), (0, JobStatus.Pending, null), (1, JobStatus.Pending, null), (2, JobStatus.Pending, null),
            (3, JobStatus.DeadLetter, JobOutcome.ReleaseLimit)], outcomes);

        await _jobs.RerunAsync(new("b1"), T0, ct);
        Assert.Equal((0, JobStatus.Pending, null), await ClaimAndRelease());
    }

    [Fact]
    public async Task A_job_interrupted_by_a_stopping_host_goes_back_to_the_queue_without_spending_an_attempt()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(_caseService, StoppingWhenRead(stopping)));
        var b = await Batches().SubmitAsync([new BatchItemRequest("subject-14", "event-14", CaseFiles())], ct);

        Assert.Equal(1, await dispatcher.RunOnceAsync(stopping.Token));
        await dispatcher.DrainAsync(ct);

        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((JobStatus.Pending, 0), (item.Status, item.AttemptCount));
        await using (var conn = await _db.OpenAsync(ct))
        {
            Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
            Assert.Equal(1, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE lease_owner IS NULL AND lease_expiry IS NULL"));
        }
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        Assert.Equal((JobStatus.Succeeded, 1), Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct)) is var done ? (done.Status, done.AttemptCount) : default);
    }

    [Theory]
    [InlineData(0, "DEAD_LETTER", JobOutcome.ReleaseLimit)]
    [InlineData(5, "RELEASED", null)]
    public async Task A_job_released_past_the_limit_is_counted_once_as_a_dead_letter(int maxReleases, string outcome, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = new ManualTimeProvider(T0);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 1, MaxReleases = maxReleases }, clock,
            new CaseAnalysisJob(_caseService, StoppingWhenRead(stopping)));
        var b = await new BatchService(_jobs, clock).SubmitAsync([new BatchItemRequest("subject-14", "event-14", CaseFiles())], ct);
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(1, await dispatcher.RunOnceAsync(stopping.Token));
        await dispatcher.DrainAsync(ct);

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((maxReleases == 0 ? JobStatus.DeadLetter : JobStatus.Pending, errorCode), (item.Status, item.ErrorCode));
    }

    private sealed class StopsThenEnds(CancellationTokenSource stopping, Exception? thrown) : IJobHandler
    {
        public string JobType => "TEST_STOPS";

        public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
        {
            await stopping.CancelAsync();
            return thrown is null ? new JobOutcome.Done() : throw thrown;
        }

        public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e);
    }

    private static Exception? Thrown(string thrown, CancellationToken stopping) => thrown switch
    {
        "cancel" => new OperationCanceledException(stopping),
        "wrapped" => new AggregateException(new InvalidOperationException("store", new TaskCanceledException())),
        "two cancellations" => new AggregateException(new OperationCanceledException(), new TaskCanceledException()),
        "cancellation and provider" => new AggregateException(new TaskCanceledException(), new WebSearchProviderFaultException("refused")),
        "cancellation and nested provider" => new AggregateException(new TaskCanceledException(),
            new AggregateException(new TaskCanceledException(), new WebSearchProviderFaultException("refused"))),
        "provider" => new WebSearchProviderFaultException("refused"),
        "other" => new InvalidOperationException("bug"),
        _ => null,
    };

    [Theory]
    [InlineData("cancel", "", JobStatus.Pending, null, 0, false)]
    [InlineData("wrapped", "", JobStatus.Pending, null, 0, false)]
    [InlineData("two cancellations", "", JobStatus.Pending, null, 0, false)]
    [InlineData("cancellation and provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("cancellation and nested provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("other", "", JobStatus.Pending, "EXCEPTION:InvalidOperationException", 1, false)]
    [InlineData("", "complete", JobStatus.Pending, "EXCEPTION:IOException", 1, false)]
    [InlineData("", "complete+fail", JobStatus.Running, null, 1, true)]
    public async Task A_stopping_host_releases_only_a_job_the_stop_interrupted(string thrown, string writesFailing, JobStatus status, string? code, int attempts, bool warned)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await _jobs.EnqueueAsync("j1", "TEST_STOPS", "b1", "k1", "{}", T0, ct);
        var queue = new ScriptedQueue(_jobs, completeFailures: writesFailing.StartsWith("complete", StringComparison.Ordinal) ? 1 : 0,
            failThrows: writesFailing.EndsWith("fail", StringComparison.Ordinal));
        var warnings = new List<string>();
        var handler = new StopsThenEnds(stopping, Thrown(thrown, stopping.Token));
        var dispatcher = new JobDispatcher(queue, new BatchOptions(), TimeProvider.System, handler) { Warn = warnings.Add };

        Assert.Equal(1, await dispatcher.RunOnceAsync(stopping.Token));
        await dispatcher.DrainAsync(ct);

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((status, code, attempts), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Equal(warned, warnings.Any(w => w.Contains("outcome not recorded (IOException)", StringComparison.Ordinal)));
    }
}
