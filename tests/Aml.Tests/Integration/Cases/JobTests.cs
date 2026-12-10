using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Txt;
using Aml.Services;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

/// <summary>Job controls on the job table: unreadable payloads, deadlines and lease ownership.</summary>
public sealed class JobTests : ServiceTestBase
{
    [Theory]
    [InlineData(JobTypes.AnalyzeCase, "not json")]
    [InlineData(JobTypes.AnalyzeCase, "{}")]
    [InlineData(JobTypes.AnalyzeCase, "null")]
    [InlineData("UNKNOWN_KIND", "{}")]
    // A stored row of a kind this build does not run (decisions.md#application-persistence-and-batch).
    [InlineData("REANALYZE_CASE", "{\"jobId\":\"j1\",\"caseId\":\"c1\",\"profileId\":\"90000011\",\"profileKey\":\"DJ:90000011\",\"version\":2}")]
    public async Task An_unreadable_payload_dead_letters_at_once(string jobType, string payload)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", jobType, "b1", "k1", payload, T0, ct);
        var batch = Batch();
        Assert.Equal(1, await batch.RunOnceAsync(ct));
        Assert.Equal(0, await batch.RunOnceAsync(ct)); // never claimed again
        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
        Assert.Equal((JobStatus.DeadLetter, BatchService.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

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
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = maxAttempts }, TimeProvider.System, new PayloadReadThrows());

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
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
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = 2 }, TimeProvider.System, new OutcomeBroken(outcomeThrows)) { Warn = warnings.Add };

        Assert.Equal(1, await batch.RunOnceAsync(ct));
        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
        Assert.Equal((JobStatus.Pending, "EXCEPTION:InvalidOperationException", 1), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Contains(warning, Assert.Single(warnings), StringComparison.Ordinal);
    }

    // A page of a batch's items reads them in (created_at, job_id) order from ix_job_batch_order: no sort of the whole batch.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_of_batch_items_is_read_in_index_order_without_sorting(bool allStatuses)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = await _db.OpenAsync(ct);
        var plan = (await c.QueryAsync<(long Id, long Parent, long NotUsed, string Detail)>("EXPLAIN QUERY PLAN " + _db.Sql["Job.ListItems"], new
        {
            batchId = "b1",
            allStatuses,
            statuses = Statuses,
            afterAt = "2026-11-04T00:00:00.0000000+00:00",
            afterId = "j1",
            limit = 50,
        })).Select(r => r.Detail).ToList();
        Assert.Equal(["SEARCH job USING INDEX ix_job_batch_order (batch_id=?)"], plan);
    }

    private static readonly string[] Statuses = ["PENDING", "FAILED"];

    [Fact]
    public async Task An_analysis_past_its_deadline_is_not_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = Batch(new BatchOptions { Timeout = TimeSpan.Zero, RetryDelay = TimeSpan.Zero });
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-11", "event-11", CaseFiles())], ct);
        await batch.RunOnceAsync(ct);

        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Pending, BatchService.Timeout), (item.Status, item.ErrorCode));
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
    [InlineData(3, JobStatus.Pending, BatchService.Timeout, 0)]
    public async Task The_deadline_runs_on_the_injected_clock(int minutes, JobStatus status, string? error, long analyses)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", stageReaders: [new Slow(clock, TimeSpan.FromMinutes(minutes))]);
        var batch = new BatchService(_jobs, new BatchOptions(), clock, new CaseAnalysisJob(service, TxtCaseReader.ReadFiles));
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-15", "event-15", CaseFiles())], ct);
        await batch.RunOnceAsync(ct);

        var item = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((status, error), (item.Status, item.ErrorCode));
        await using var conn = await _db.OpenAsync(ct);
        Assert.Equal(analyses, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
    }

    [Fact]
    public async Task A_batch_items_Case_takes_its_jobs_id_so_a_replay_stores_the_same_Case()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = Batch();
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-12", "event-12", CaseFiles())], ct);
        await batch.RunOnceAsync(ct);
        var first = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Succeeded, first.JobId), (first.Status, first.CaseId));

        // A power loss took the job's outcome but kept its Case: the job is due again and runs again.
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("UPDATE job SET status = 'PENDING', case_id = NULL, analysis_revision = NULL, completed_at = NULL WHERE job_id = @id", new { id = first.JobId });
        await batch.RunOnceAsync(ct);

        var replayed = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.Succeeded, first.JobId, 1), (replayed.Status, replayed.CaseId, replayed.AnalysisRevision));
        await using var check = await _db.OpenAsync(ct);
        Assert.Equal(1, await check.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM aml_case"));
    }

    [Fact]
    public async Task Every_write_a_job_makes_is_replayable()
    {
        var ct = TestContext.Current.CancellationToken;
        var seen = new System.Collections.Concurrent.ConcurrentBag<(string Call, bool Replayable)>();
        var queue = Record<IJobStore>(_jobs, seen);
        var batch = new BatchService(queue, new BatchOptions(), TimeProvider.System,
            new CaseAnalysisJob(new CaseService(Record<ICaseStore>(_cases, seen), TimeProvider.System, TestDates.Taipei, "test"), TxtCaseReader.ReadFiles));
        await batch.SubmitAsync([new BatchItemRequest("subject-13", "event-13", CaseFiles())], ct);
        seen.Clear();
        await batch.RunOnceAsync(ct);

        Assert.Contains(seen, s => s.Call == nameof(ICaseStore.AcceptAnalysisAsync));
        Assert.Contains(seen, s => s.Call == nameof(IJobStore.CompleteAsync));
        Assert.All(seen, s => Assert.True(s.Replayable, s.Call));
    }

    private static T Record<T>(T inner, System.Collections.Concurrent.ConcurrentBag<(string, bool)> seen) where T : class
    {
        var proxy = System.Reflection.DispatchProxy.Create<T, Recording<T>>();
        ((Recording<T>)(object)proxy).Attach(inner, seen);
        return proxy;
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
    public async Task Batch_items_page_oldest_first_and_filter_by_view_or_status()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = Batch();
        string[] ids = ["j0", "j1", "j2", "j3", "j4"];
        int[] seconds = [0, 1, 2, 2, 3]; // j2 and j3 tie on created_at: the job id breaks it
        foreach (var (id, s) in ids.Zip(seconds))
            await _jobs.EnqueueAsync(id, "T", "b1", id, "{}", T0.AddSeconds(s), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("UPDATE job SET status = 'SUCCEEDED' WHERE job_id = 'j0'; UPDATE job SET status = 'DEAD_LETTER' WHERE job_id = 'j3';");

        async Task<List<string>> All(BatchView view, JobStatus? status = null)
        {
            var seen = new List<string>();
            (DateTimeOffset, string)? after = null;
            while (true)
            {
                var page = (await batch.GetAsync("b1", ct, view, status, 2, after))!;
                Assert.InRange(page.Items.Count, 1, 2);
                Assert.Equal((3, 0, 1, 1), (page.Pending, page.Running, page.Succeeded, page.DeadLetter));
                seen.AddRange(page.Items.Select(i => i.JobId));
                if (page.NextPageToken is null) return seen;
                Assert.True(PageToken.TryDecode(page.NextPageToken, out var key));
                after = key;
            }
        }

        Assert.Equal(ids, await All(BatchView.Every));
        Assert.Equal(["j1", "j2", "j3", "j4"], await All(BatchView.NotYetSucceeded));
        Assert.Equal(["j3"], await All(BatchView.Every, JobStatus.DeadLetter));
        Assert.Null(await batch.GetAsync("unknown", ct));
    }

    [Fact]
    public async Task Only_the_lease_owner_can_renew_complete_or_fail()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct);
        Assert.False(await _jobs.RenewLeaseAsync("j1", "b", T0.AddMinutes(5), ct));
        Assert.False(await _jobs.CompleteAsync("j1", "b", "c", 1, T0, ct));
        Assert.False(await _jobs.FailAsync("j1", "b", true, "X", T0, T0, ct));
        Assert.Null(await _jobs.ReleaseAsync("j1", "b", 5, 3, T0, ct));
        Assert.True(await _jobs.RenewLeaseAsync("j1", "a", T0.AddMinutes(5), ct));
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
            var released = await _jobs.ReleaseAsync("j1", "a", maxReleases: 2, maxAttempts: 3, T0, ct);
            var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
            Assert.Equal(item.Status, released); // the status it reports is the one it stored
            return (item.AttemptCount, item.Status, item.ErrorCode);
        }
        var outcomes = new List<(int, JobStatus, string?)>();
        for (var i = 0; i < 5; i++) outcomes.Add(await ClaimAndRelease());
        // Two releases refunded, then each interruption counts until the third attempt is spent.
        Assert.Equal([(0, JobStatus.Pending, null), (0, JobStatus.Pending, null), (1, JobStatus.Pending, null), (2, JobStatus.Pending, null),
            (3, JobStatus.DeadLetter, BatchService.ReleaseLimit)], outcomes);

        await _jobs.RerunAsync("b1", T0, ct);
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
        Assert.Equal(reclaimed == 1 ? JobStatus.Pending : JobStatus.Running, Assert.Single(await _jobs.ListItemsAsync("b1", ct)).Status);
    }

    [Fact]
    public async Task A_finished_job_takes_no_further_outcome()
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.ClaimAsync("a", 1, T0, T0.AddMinutes(1), ct);
        Assert.True(await _jobs.CompleteAsync("j1", "a", "c", 1, T0, ct));
        Assert.False(await _jobs.FailAsync("j1", "a", true, "X", T0, T0, ct));
        Assert.Null(await _jobs.ReleaseAsync("j1", "a", 5, 3, T0, ct));
        Assert.Equal((JobStatus.Succeeded, "c"), Assert.Single(await _jobs.ListItemsAsync("b1", ct)) is var i ? (i.Status, i.CaseId) : default);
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
        var batch = Batch();
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        await _jobs.EnqueueAsync("j2", "T", "b1", "k2", "{}", T0, ct);
        await batch.RunOnceAsync(ct); // both dead-letter (unreadable payload), each claimed once
        await _jobs.RerunAsync("b1", T0, ct);
        await batch.RunOnceAsync(ct); // claimed again, back at attempt 1, by the same process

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
        var batch = new BatchService(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(_caseService, ReadThenStop));
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-14", "event-14", CaseFiles())], ct);

        Assert.Equal(1, await batch.RunOnceAsync(stopping.Token));
        await batch.DrainAsync(ct);

        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((JobStatus.Pending, 0), (item.Status, item.AttemptCount));
        await using (var conn = await _db.OpenAsync(ct))
        {
            Assert.Equal(0, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM case_analysis"));
            Assert.Equal(1, await conn.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE lease_owner IS NULL AND lease_expiry IS NULL"));
        }
        Assert.Equal(1, await batch.RunOnceAsync(ct)); // due at once, not after a lease or a backoff
        Assert.Equal((JobStatus.Succeeded, 1), Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct)) is var done ? (done.Status, done.AttemptCount) : default);
    }

    // aml.job.attempts as the worker counts a job the store dead-letters itself: once, as DEAD_LETTER with the store's error
    // code; a job it only puts back is RECLAIMED or RELEASED, with no error code. FlowMeasurements keeps the measurements of
    // this test's flow only (the worker's job tasks inherit it), so other tests' jobs are never counted here.

    [Theory]
    [InlineData(1, "DEAD_LETTER", BatchService.LeaseExpired)] // attempt 1 of 1 spent
    [InlineData(2, "RECLAIMED", null)]
    public async Task A_lease_reclaimed_past_its_attempts_is_counted_once_as_a_dead_letter(int maxAttempts, string outcome, string? errorCode)
    {
        var ct = TestContext.Current.CancellationToken;
        await _jobs.EnqueueAsync("j1", "T", "b1", "k1", "{}", T0, ct);
        Assert.Single(await _jobs.ClaimAsync("dead-worker", 1, T0, T0.AddMinutes(1), ct));
        var clock = new ManualTimeProvider(T0.AddMinutes(2)); // the lease has expired
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = maxAttempts }, clock, new CaseAnalysisJob(_caseService, TxtCaseReader.ReadFiles));
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(0, await batch.RunOnceAsync(ct)); // a reclaimed job waits its retry delay
        Assert.Equal(0, await batch.RunOnceAsync(ct)); // and nothing is counted twice

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
        Assert.Equal(maxAttempts == 1 ? JobStatus.DeadLetter : JobStatus.Pending, item.Status);
    }

    [Theory]
    [InlineData(0, "DEAD_LETTER", BatchService.ReleaseLimit)] // no release given back, attempt 1 of 1 spent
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
        var batch = new BatchService(_jobs, new BatchOptions { MaxAttempts = 1, MaxReleases = maxReleases }, new ManualTimeProvider(T0),
            new CaseAnalysisJob(_caseService, ReadThenStop));
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-14", "event-14", CaseFiles())], ct);
        using var attempts = new FlowMeasurements("aml.job.attempts");

        Assert.Equal(1, await batch.RunOnceAsync(stopping.Token));
        await batch.DrainAsync(ct);

        Assert.Equal([(1L, outcome, errorCode)], attempts.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!, (string?)m.Tags.GetValueOrDefault("error_code"))));
        var item = Assert.Single(await _jobs.ListItemsAsync(b.BatchId, ct));
        Assert.Equal((maxReleases == 0 ? JobStatus.DeadLetter : JobStatus.Pending, errorCode), (item.Status, item.ErrorCode));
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

        Assert.Equal(["j1"], claimed.Select(j => j.JobId));
        Assert.All(await _jobs.ListItemsAsync("b1", ct), i => Assert.Equal((JobStatus.Running, 1), (i.Status, i.AttemptCount)));
        Assert.False(await _jobs.RenewLeaseAsync("j2", "a", T0.AddMinutes(6), ct));
        Assert.True(await _jobs.RenewLeaseAsync("j2", "b", T0.AddMinutes(6), ct));
    }

    [Fact]
    public async Task A_job_that_lost_its_lease_before_writing_stores_no_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = new BatchService(new ScriptedQueue(_jobs, leaseLost: true), new BatchOptions { RetryDelay = TimeSpan.Zero }, TimeProvider.System,
            new CaseAnalysisJob(_caseService, TxtCaseReader.ReadFiles));
        var b = await batch.SubmitAsync([new BatchItemRequest("subject-11", "event-11", CaseFiles())], ct);

        Assert.Equal(1, await batch.RunOnceAsync(ct));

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
            "provider" => new Aml.Core.Search.WebSearchProviderFaultException("refused"),
            "other" => new InvalidOperationException("bug"),
            _ => null,
        };
        await _jobs.EnqueueAsync("j1", "TEST_STOPS", "b1", "k1", "{}", T0, ct);
        var queue = new ScriptedQueue(_jobs, completeThrows: writesFailing.StartsWith("complete", StringComparison.Ordinal),
            failThrows: writesFailing.EndsWith("fail", StringComparison.Ordinal));
        var warnings = new List<string>();
        var batch = new BatchService(queue, new BatchOptions(), TimeProvider.System, new StopsThenEnds(stopping, exception)) { Warn = warnings.Add };

        Assert.Equal(1, await batch.RunOnceAsync(stopping.Token));
        await batch.DrainAsync(ct);

        var item = Assert.Single(await _jobs.ListItemsAsync("b1", ct));
        Assert.Equal((status, code, attempts), (item.Status, item.ErrorCode, item.AttemptCount));
        Assert.Equal(warned, warnings.Any(w => w.Contains("outcome not recorded (IOException)", StringComparison.Ordinal)));
    }

    /// <summary>The job table as a worker may meet it: its lease passed to another worker (renewing fails), or a write failing.</summary>
    private sealed class ScriptedQueue(IJobStore inner, bool leaseLost = false, bool completeThrows = false, bool failThrows = false) : IJobStore
    {
        public Task<bool> RenewLeaseAsync(string jobId, string leaseOwner, DateTimeOffset leaseExpiry, CancellationToken ct) =>
            leaseLost ? Task.FromResult(false) : inner.RenewLeaseAsync(jobId, leaseOwner, leaseExpiry, ct);
        public Task<IReadOnlyList<string>> EnqueueAsync(IReadOnlyList<NewJob> jobs, DateTimeOffset now, CancellationToken ct) => inner.EnqueueAsync(jobs, now, ct);
        public Task<IReadOnlyList<ClaimedJob>> ClaimAsync(string leaseOwner, int take, DateTimeOffset now, DateTimeOffset leaseExpiry, CancellationToken ct) =>
            inner.ClaimAsync(leaseOwner, take, now, leaseExpiry, ct);
        public Task<bool> CompleteAsync(string jobId, string leaseOwner, string? caseId, int? revision, DateTimeOffset now, CancellationToken ct) =>
            completeThrows ? throw new IOException("disk") : inner.CompleteAsync(jobId, leaseOwner, caseId, revision, now, ct);
        public Task<bool> FailAsync(string jobId, string leaseOwner, bool deadLetter, string errorCode, DateTimeOffset nextAttemptAt, DateTimeOffset now, CancellationToken ct) =>
            failThrows ? throw new IOException("disk") : inner.FailAsync(jobId, leaseOwner, deadLetter, errorCode, nextAttemptAt, now, ct);
        public Task<bool> DeferAsync(string jobId, string leaseOwner, string errorCode, DateTimeOffset nextAttemptAt, CancellationToken ct) =>
            inner.DeferAsync(jobId, leaseOwner, errorCode, nextAttemptAt, ct);
        public Task<JobStatus?> ReleaseAsync(string jobId, string leaseOwner, int maxReleases, int maxAttempts, DateTimeOffset now, CancellationToken ct) => inner.ReleaseAsync(jobId, leaseOwner, maxReleases, maxAttempts, now, ct);
        public Task<(int Reclaimed, int DeadLettered)> ReclaimExpiredAsync(int maxAttempts, DateTimeOffset now, DateTimeOffset retryAt, CancellationToken ct) => inner.ReclaimExpiredAsync(maxAttempts, now, retryAt, ct);
        public Task<IReadOnlyList<JobItem>> ListItemsAsync(string batchId, CancellationToken ct,
            IReadOnlyCollection<JobStatus>? statuses = null, (DateTimeOffset At, string Id)? after = null, int limit = int.MaxValue) =>
            inner.ListItemsAsync(batchId, ct, statuses, after, limit);
        public Task<IReadOnlyDictionary<JobStatus, int>> CountsAsync(string batchId, CancellationToken ct) => inner.CountsAsync(batchId, ct);
        public Task<int> RerunAsync(string batchId, DateTimeOffset now, CancellationToken ct) => inner.RerunAsync(batchId, now, ct);
        public Task<(string BatchId, JobItem Item)?> GetByKeyAsync(string idempotencyKey, CancellationToken ct) => inner.GetByKeyAsync(idempotencyKey, ct);
    }
}
