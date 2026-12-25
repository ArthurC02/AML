using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Architecture.Cases;

/// <summary>A Case's LOOK_UP_JUDGMENTS job under retries, a lost lease and dead-lettering (external-sources.md#the-judgment-lookup-of-a-case).
/// Invented names.</summary>
[Architecture(typeof(CaseLookupJob))]
public sealed class LookupRetryTests : ServiceTestBase
{
    private readonly ManualTimeProvider _clock = new(T0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<CaseId> CaseAsync()
    {
        var files = ListSearchFiles.Case(LookupJobs.Name);
        return (await _caseService.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
    }

    /// <summary>The lookup store, whose first save fails as a full disk does.</summary>
    private sealed class SaveFailsOnce(IJudgmentLookupStore inner) : IJudgmentLookupStore
    {
        private int _failures = 1;

        public Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct) => inner.GetAsync(lookupId, ct);
        public Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct) => inner.LatestAsync(caseId, ct);
        public Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct) =>
            Interlocked.Decrement(ref _failures) >= 0 ? throw new IOException("disk") : inner.SaveAsync(run, leaseOwner, ct);
    }

    // One read of getDocuments takes 500.
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void The_judgments_of_one_lookup_are_as_many_as_one_read_takes(int most, bool taken) =>
        Assert.Equal(taken ? null : "JudgmentLookup:MaxJudgments must be 1 to 500.", Record.Exception(new JudgmentLookupOptions { MaxJudgments = most }.Validate)?.Message);

    // The revision written, the run not saved: the retry finds its own revision, though a later one came since, and neither
    // asks the platform again nor writes another.
    [Fact]
    public async Task A_retry_after_its_revision_was_written_records_it_and_asks_nothing_again()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock, s => new SaveFailsOnce(s));
        lookups.Finds(LookupPages.Judgment($"被告{LookupJobs.Name}涉嫌詐欺，遭起訴。"));
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        await Assert.ThrowsAsync<IOException>(() => lookups.RunAsync(run, Ct));
        var files = new Dictionary<string, string>((await _cases.LatestInputAsync(caseId, Ct))!) { ["客戶-聯絡資料.txt"] = "永久地址(國家)\n地址\n臺北市中正區範例路2號\n國家\nTaiwan\n" };
        await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), Ct, files);

        Assert.Equal(new JobOutcome.Done(caseId, 2), await lookups.RunAsync(run, Ct));

        Assert.Equal((LookupRunStatus.Completed, (int?)2), ((await lookups.Store.GetAsync(run.LookupId, Ct))!.Status, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Revision));
        Assert.Equal(3, (await _cases.GetAsync(caseId, Ct))!.CurrentRevision);
        Assert.Single(lookups.Platform.Asked);
    }

    // The retry records the 100 its revision holds; asking again it would have taken the 101st and named that batch its own.
    [Fact]
    public async Task A_retry_after_its_revision_was_written_leaves_the_next_judgments_to_the_next_lookup()
    {
        var platform = new PagedJudgments(100) { Held = LookupJobs.Judgments(101) };
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock, s => new SaveFailsOnce(s), platform.Client(_clock));
        lookups.Finds([.. platform.Held]);
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        await Assert.ThrowsAsync<IOException>(() => lookups.RunAsync(run, Ct));

        await lookups.RunAsync(run, Ct);

        var retried = (await lookups.Store.GetAsync(run.LookupId, Ct))!;
        Assert.Equal((1, (int?)2, 100, false), (platform.Asked, retried.Revision, retried.Result!.Judgments.Count, retried.Result.Complete));
        var next = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal(((int?)3, 101, true), (next.Revision, next.Result!.Judgments.Count(j => j.Pinned), next.Result.Complete));
    }

    [Fact]
    public async Task A_job_run_again_after_it_completed_does_nothing()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        await lookups.RunAsync(run, Ct);

        Assert.Equal(new JobOutcome.Done(caseId, 2), await lookups.RunAsync(run, Ct));

        Assert.Equal((1, 2), (lookups.Platform.Asked.Count, (await _cases.GetAsync(caseId, Ct))!.CurrentRevision));
    }

    [Fact]
    public async Task An_attempt_that_lost_its_lease_does_not_save_the_run()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        var run = await lookups.SubmitAsync(await CaseAsync(), Ct);
        await lookups.HoldAsync(run, "another-worker", Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => lookups.Job.RunAsync(LookupJobs.Attempt(run), Ct));

        Assert.Equal(LookupRunStatus.Queued, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Status);
    }

    // A platform that cannot answer is retried, then the run is FAILED with the job's code, no revision written; the operator's
    // rerun queues it again and it completes.
    [Fact]
    public async Task A_platform_that_never_answers_fails_the_run_and_a_rerun_completes_it()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        lookups.Platform.Failure = new PlatformUnavailableException("The platform answered 503.");
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        var worker = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, _clock, lookups.Job);
        await worker.RunOnceAsync(Ct);
        await worker.RunOnceAsync(Ct);

        var failed = (await lookups.Store.GetAsync(run.LookupId, Ct))!;
        Assert.Equal((LookupRunStatus.Failed, "PLATFORM_UNAVAILABLE", null, 2), (failed.Status, failed.Problem, failed.Result, lookups.Platform.Asked.Count));
        Assert.Equal(1, (await _cases.GetAsync(caseId, Ct))!.CurrentRevision);

        lookups.Platform.Failure = null;
        Assert.Equal(1, await Batches(_clock).RerunAsync(run.BatchId, Ct));
        Assert.Equal((LookupRunStatus.Queued, null), ((await lookups.Store.GetAsync(run.LookupId, Ct))!.Status, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Problem));
        await worker.RunOnceAsync(Ct);

        Assert.Equal(LookupRunStatus.Completed, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Status);
    }

    [Fact]
    public async Task A_job_on_a_host_without_a_lookup_is_dead_lettered()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        var run = await lookups.SubmitAsync(await CaseAsync(), Ct);
        var unconfigured = new CaseLookupJob(lookups.Store, lookups.Documents, _cases, _caseService, new FakeCaseInputFiles(TxtCaseReader.ReadFiles), new(), _clock);

        Assert.Equal(new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost), await unconfigured.RunAsync(LookupJobs.Attempt(run), Ct));
        Assert.False(unconfigured.Configured);
    }
}
