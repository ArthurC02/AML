using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;
using Dapper;

namespace Aml.Tests.Architecture.Host;

/// <summary>
/// Job controls on the job table: faults retried under the attempts, deadlines, lease ownership and reclaim, release
/// caps, and a stopping host.
/// </summary>
[Architecture(typeof(JobDispatcher), typeof(JobOutcomeRecorder), typeof(JobStore))]
public sealed class JobTests : ServiceTestBase
{
    /// <summary>Its payload's reading fails with what no handler names.</summary>
    private sealed class PayloadReadThrows : IJobHandler
    {
        public string JobType => "TEST_PAYLOAD_THROWS";

        public Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct) => throw new InvalidOperationException("payload reader bug");
    }

    // pipeline-api-and-batch.md#job-handlers: the payload is read inside the attempt, so an exception there that is not an
    // unreadable payload is a fault, EXCEPTION:<type>, retried until the attempts are spent.
    [Theory]
    [InlineData(2, JobStatus.Pending)]
    [InlineData(1, JobStatus.DeadLetter)]
    public async Task A_payload_whose_reading_throws_is_a_fault_retried_under_the_attempts(int maxAttempts, JobStatus status)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "TEST_PAYLOAD_THROWS", "b1", "k1", "{}", T0, ct);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = maxAttempts }, TimeProvider.System, new PayloadReadThrows());

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((status, "EXCEPTION:InvalidOperationException", 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    /// <summary>Its attempt fails, and its mapping of the failure throws or calls it done.</summary>
    private sealed class OutcomeBroken(bool outcomeThrows) : IJobHandler
    {
        public string JobType => "TEST_OUTCOME_BROKEN";

        public Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct) => throw new InvalidOperationException("attempt failed");

        public JobOutcome? Outcome(Exception e) => outcomeThrows ? throw new FormatException("mapping bug") : new JobOutcome.Done();
    }

    // pipeline-api-and-batch.md#job-handlers: a handler's outcome that throws, or that calls a failed attempt done, is recorded
    // as the attempt's own fault, at once, with a warning; the job is not left RUNNING.
    [Theory]
    [InlineData(true, "threw FormatException")]
    [InlineData(false, "called InvalidOperationException done")]
    public async Task A_handler_outcome_that_throws_or_calls_a_failure_done_records_the_attempt_fault(bool outcomeThrows, string warning)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "TEST_OUTCOME_BROKEN", "b1", "k1", "{}", T0, ct);
        var warnings = new List<string>();
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2 }, TimeProvider.System, new OutcomeBroken(outcomeThrows)) { Warn = warnings.Add };

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.Pending, "EXCEPTION:InvalidOperationException", 1), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Contains(warning, Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_analysis_past_its_deadline_is_not_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = Batches();
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-11", "event-11", CaseFiles())], ct);
        await Dispatcher(new BatchOptions { Timeout = TimeSpan.Zero, RetryDelay = TimeSpan.Zero }).RunOnceAsync(ct);

        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Pending, JobOutcome.Timeout), (item.Status, item.ErrorCode));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
    }

    private sealed class Slow(ManualTimeProvider clock, TimeSpan takes) : IStageReader
    {
        public string Name => "llm";

        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            clock.Advance(takes);
            return new(LegalStage.Unknown);
        }
    }

    /// <summary>The deadline (Batch:Timeout, 2 min by default) runs on the injected clock: an analysis that takes 3 min by it is
    /// TIMEOUT and not written, one that takes 1 min is written.</summary>
    [Theory]
    [InlineData(1, JobStatus.Succeeded, null, 1)]
    [InlineData(3, JobStatus.Pending, JobOutcome.Timeout, 0)]
    public async Task The_deadline_runs_on_the_injected_clock(int minutes, JobStatus status, string? error, long analyses)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReaders: [new Slow(clock, TimeSpan.FromMinutes(minutes))]);
        var batch = new BatchService(_jobs, clock);
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-15", "event-15", CaseFiles())], ct);
        await new JobDispatcher(_jobs, new BatchOptions(), clock, new CaseAnalysisJob(service, new TxtCaseReader())).RunOnceAsync(ct);

        var item = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((status, error), (item.Status, item.ErrorCode));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(analyses, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
    }

    /// <summary>Records, for each call, whether it was made in a replayable flow.</summary>
    public class Recording<T> : System.Reflection.DispatchProxy where T : class
    {
        private T _inner = null!;
        private System.Collections.Concurrent.ConcurrentBag<(string, bool)> _seen = null!;

        internal void Attach(T inner, System.Collections.Concurrent.ConcurrentBag<(string, bool)> seen) => (_inner, _seen) = (inner, seen);

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            _seen.Add((targetMethod!.Name, WriteDurability.IsReplayable));
            return targetMethod.Invoke(_inner, args);
        }
    }

    [Fact]
    public async Task Only_the_lease_owner_can_renew_complete_or_fail()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct);
        Assert.False(await _jobs.RenewLeaseAsync(new("j1"), "b", T0.AddMinutes(5), ct));
        Assert.False(await _jobs.CompleteAsync(new("j1"), "b", new CaseId("c"), 1, T0, ct));
        Assert.False(await _jobs.FailAsync(new("j1"), "b", true, "X", T0, T0, ct));
        Assert.Null(await _jobs.ReleaseAsync(new("j1"), "b", 5, 3, T0, ct));
        Assert.True(await _jobs.RenewLeaseAsync(new("j1"), "a", T0.AddMinutes(5), ct));
        Assert.Equal((0, 0), await _jobs.ReclaimExpiredAsync(3, T0.AddMinutes(2), T0.AddMinutes(2), ct)); // renewed past the original expiry
    }

    [Fact]
    public async Task A_job_released_more_than_the_cap_spends_its_attempts_dead_letters_and_a_rerun_resets_the_count()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        async Task<(int, JobStatus, string?)> ClaimAndRelease()
        {
            Assert.Single(await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct));
            var released = await _jobs.ReleaseAsync(new("j1"), "a", maxReleases: 2, maxAttempts: 3, T0, ct);
            var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
            Assert.Equal(item.Status, released); // the status it reports is the one it stored
            return (item.AttemptCount, item.Status, item.ErrorCode);
        }
        var outcomes = new List<(int, JobStatus, string?)>();
        for (var i = 0; i < 5; i++) outcomes.Add(await ClaimAndRelease());
        // Two releases refunded, then each interruption counts until the third attempt is spent.
        Assert.Equal([(0, JobStatus.Pending, null), (0, JobStatus.Pending, null), (1, JobStatus.Pending, null), (2, JobStatus.Pending, null),
            (3, JobStatus.DeadLetter, JobOutcome.ReleaseLimit)], outcomes);

        await _jobs.RerunAsync(new("b1"), T0, ct);
        Assert.Equal((0, JobStatus.Pending, null), await ClaimAndRelease()); // a fresh budget, releases included
    }

    // A lease holds up to and including its expiry; one tick past it the job is reclaimed.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public async Task A_lease_is_reclaimed_only_after_its_expiry(long ticksPast, int reclaimed)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct));

        var now = T0.AddMinutes(1).AddTicks(ticksPast);
        Assert.Equal((reclaimed, 0), await _jobs.ReclaimExpiredAsync(3, now, now, ct));
        Assert.Equal(reclaimed == 1 ? JobStatus.Pending : JobStatus.Running, Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct)).Status);
    }

    [Fact]
    public async Task Each_claim_has_its_own_lease_owner_so_a_stale_attempt_in_the_same_process_is_shut_out()
    {
        var ct = TestContext.Current.CancellationToken;
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("""
                CREATE TABLE claim_owner (job_id TEXT, owner TEXT);
                CREATE TRIGGER record_claim AFTER UPDATE OF status ON job WHEN NEW.status = 'RUNNING'
                BEGIN INSERT INTO claim_owner VALUES (NEW.job_id, NEW.lease_owner); END;
                """);
        var dispatcher = Dispatcher();
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0, ct);
        await dispatcher.RunOnceAsync(ct); // both dead-letter (unreadable payload), each claimed once
        await _jobs.RerunAsync(new("b1"), T0, ct);
        await dispatcher.RunOnceAsync(ct); // claimed again, back at attempt 1, by the same process

        await using var check = await _db.OpenAsync(ct);
        var owners = (await check.QueryAsync<(string JobId, string Owner)>("SELECT job_id, owner FROM claim_owner ORDER BY rowid")).ToList();
        Assert.Equal(["j1", "j2", "j1", "j2"], owners.Select(o => o.JobId));
        Assert.Equal(2, owners.Select(o => o.Owner).Distinct().Count()); // one owner per claim round, not per process
    }

    [Fact]
    public async Task A_job_interrupted_by_a_stopping_host_goes_back_to_the_queue_without_spending_an_attempt()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Aml.Core.Cases.CaseInput ReadThenStop(IReadOnlyDictionary<string, string> files)
        {
            var input = TxtCaseReader.ReadFiles(files);
            stopping.Cancel(); // the host stops while the job runs
            return input;
        }
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(_caseService, new FakeCaseInputFiles(ReadThenStop)));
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
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct)); // due at once, not after a lease or a backoff
        Assert.Equal((JobStatus.Succeeded, 1), Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct)) is var done ? (done.Status, done.AttemptCount) : default);
    }

    // aml.job.attempts as the worker counts a job the store dead-letters itself: once, as DEAD_LETTER with the store's error
    // code; a job it only puts back is RECLAIMED or RELEASED, with no error code. FlowMeasurements keeps the measurements of
    // this test's flow only (the worker's job tasks inherit it), so other tests' jobs are never counted here.

    [Theory]
    [InlineData(1, "DEAD_LETTER", JobOutcome.LeaseExpired)] // attempt 1 of 1 spent
    [InlineData(2, "RECLAIMED", null)]
    public async Task A_lease_reclaimed_past_its_attempts_is_counted_once_as_a_dead_letter(int maxAttempts, string outcome, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct));
        var clock = new ManualTimeProvider(T0.AddMinutes(2)); // the lease has expired
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = maxAttempts }, clock, new CaseAnalysisJob(_caseService, new TxtCaseReader()));
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(0, await dispatcher.RunOnceAsync(ct)); // a reclaimed job waits its retry delay
        Assert.Equal(0, await dispatcher.RunOnceAsync(ct)); // and nothing is counted twice

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal(maxAttempts == 1 ? JobStatus.DeadLetter : JobStatus.Pending, item.Status);
    }

    [Theory]
    [InlineData(0, "DEAD_LETTER", JobOutcome.ReleaseLimit)] // no release given back, attempt 1 of 1 spent
    [InlineData(5, "RELEASED", null)]
    public async Task A_job_released_past_the_limit_is_counted_once_as_a_dead_letter(int maxReleases, string outcome, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Aml.Core.Cases.CaseInput ReadThenStop(IReadOnlyDictionary<string, string> files)
        {
            var input = TxtCaseReader.ReadFiles(files);
            stopping.Cancel(); // the host stops while the job runs
            return input;
        }
        var clock = new ManualTimeProvider(T0);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 1, MaxReleases = maxReleases }, clock,
            new CaseAnalysisJob(_caseService, new FakeCaseInputFiles(ReadThenStop)));
        var b = await new BatchService(_jobs, clock).SubmitAsync([new BatchItemRequest("subject-14", "event-14", CaseFiles())], ct);
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(1, await dispatcher.RunOnceAsync(stopping.Token));
        await dispatcher.DrainAsync(ct);

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((maxReleases == 0 ? JobStatus.DeadLetter : JobStatus.Pending, errorCode), (item.Status, item.ErrorCode));
    }

    // poc-delivery-plan.md#service: aml.job.wait is a claimed job's time since it was due, a retry's backoff left out.
    [Fact]
    public async Task A_claimed_job_s_wait_is_counted_from_when_it_was_due()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("w", 1, T0, T0.AddMinutes(5), ct));
        Assert.True(await _jobs.FailAsync(new("j1"), "w", false, "ANALYSIS_FAILED", T0.AddMinutes(10), T0, ct));
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0, ct);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), new ManualTimeProvider(T0.AddMinutes(15)), new CaseAnalysisJob(_caseService, new TxtCaseReader()));
        using var waits = new FlowMeasurements("aml.job.wait");

        Assert.Equal(2, await dispatcher.RunOnceAsync(ct));

        Assert.Equal([300L, 900L], waits.Seen.Select(m => m.Value).Order());
    }

    [Fact]
    public async Task A_job_another_worker_claimed_after_the_list_was_read_is_not_claimed_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0.AddSeconds(1), ct);
        // Worker "b" takes j2 between worker "a" reading the claimable list and claiming j2.
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("""
                CREATE TRIGGER other_worker AFTER UPDATE OF status ON job WHEN NEW.job_id = 'j1' AND NEW.status = 'RUNNING'
                BEGIN UPDATE job SET status = 'RUNNING', lease_owner = 'b', lease_expiry = NEW.lease_expiry, attempt_count = attempt_count + 1 WHERE job_id = 'j2'; END;
                """);

        var claimed = await _jobs.ClaimAsync("a", 2, T0.AddMinutes(1), T0.AddMinutes(5), ct);

        Assert.Equal([new JobId("j1")], claimed.Select(j => j.JobId));
        Assert.All(await _jobs.ListItemsAsync(new("b1"), ct), i => Assert.Equal((JobStatus.Running, 1), (i.Status, i.AttemptCount)));
        Assert.False(await _jobs.RenewLeaseAsync(new("j2"), "a", T0.AddMinutes(6), ct));
        Assert.True(await _jobs.RenewLeaseAsync(new("j2"), "b", T0.AddMinutes(6), ct));
    }

    [Fact]
    public async Task A_job_that_lost_its_lease_before_writing_stores_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue(_jobs, leaseLost: true);
        var dispatcher = new JobDispatcher(queue, new BatchOptions { RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(_caseService, new TxtCaseReader()));
        var b = await new BatchService(queue, TimeProvider.System).SubmitAsync([new BatchItemRequest("subject-11", "event-11", CaseFiles())], ct);

        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((JobStatus.Pending, 1, null), (item.Status, item.AttemptCount, item.AnalysisRevision));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT current_revision FROM aml_case"));
    }

    /// <summary>Its attempt makes the host stop, then ends as given; its failures map as the search job's do.</summary>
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

    // pipeline-api-and-batch.md#job-handlers: while the host stops, only the stop itself (or an error wrapping it) releases the
    // job; anything else, the completion write's failure included, is recorded as when the host is not stopping.
    [Theory]
    [InlineData("cancel", "", JobStatus.Pending, null, 0, false)]
    [InlineData("wrapped", "", JobStatus.Pending, null, 0, false)]
    [InlineData("two cancellations", "", JobStatus.Pending, null, 0, false)]
    // A real fault beside a cancellation is not the stop, and is the exception judged.
    [InlineData("cancellation and provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("cancellation and nested provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("provider", "", JobStatus.DeadLetter, "SEARCH_PROVIDER_FAULT", 1, false)]
    [InlineData("other", "", JobStatus.Pending, "EXCEPTION:InvalidOperationException", 1, false)]
    [InlineData("", "complete", JobStatus.Pending, "EXCEPTION:IOException", 1, false)]
    // The failure cannot be recorded either: the warning is written and the job waits for its lease to expire.
    [InlineData("", "complete+fail", JobStatus.Running, null, 1, true)]
    public async Task A_stopping_host_releases_only_a_job_the_stop_interrupted(string thrown, string writesFailing, JobStatus status, string? code, int attempts, bool warned)
    {
        var ct = TestContext.Current.CancellationToken;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception? exception = thrown switch
        {
            "cancel" => new OperationCanceledException(stopping.Token),
            "wrapped" => new AggregateException(new InvalidOperationException("store", new TaskCanceledException())),
            "two cancellations" => new AggregateException(new OperationCanceledException(), new TaskCanceledException()),
            "cancellation and provider" => new AggregateException(new TaskCanceledException(), new Aml.Core.Search.WebSearchProviderFaultException("refused")),
            "cancellation and nested provider" => new AggregateException(new TaskCanceledException(),
                new AggregateException(new TaskCanceledException(), new Aml.Core.Search.WebSearchProviderFaultException("refused"))),
            "provider" => new Aml.Core.Search.WebSearchProviderFaultException("refused"),
            "other" => new InvalidOperationException("bug"),
            _ => null,
        };
        await _jobs.EnqueueAsync("j1", "TEST_STOPS", "b1", "k1", "{}", T0, ct);
        var queue = new ScriptedQueue(_jobs, completeFailures: writesFailing.StartsWith("complete", StringComparison.Ordinal) ? 1 : 0,
            failThrows: writesFailing.EndsWith("fail", StringComparison.Ordinal));
        var warnings = new List<string>();
        var dispatcher = new JobDispatcher(queue, new BatchOptions(), TimeProvider.System, new StopsThenEnds(stopping, exception)) { Warn = warnings.Add };

        Assert.Equal(1, await dispatcher.RunOnceAsync(stopping.Token));
        await dispatcher.DrainAsync(ct);

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((status, code, attempts), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Equal(warned, warnings.Any(w => w.Contains("outcome not recorded (IOException)", StringComparison.Ordinal)));
    }
}
