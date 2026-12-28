using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Architecture.Cases;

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

    private sealed class SaveFailsOnce(IJudgmentLookupStore inner) : IJudgmentLookupStore
    {
        private int _failures = 1;

        public Task QueueAsync(JudgmentLookupRun run, NewJob job, CancellationToken ct) => inner.QueueAsync(run, job, ct);
        public Task<JudgmentLookupRun?> GetAsync(LookupId lookupId, CancellationToken ct) => inner.GetAsync(lookupId, ct);
        public Task<JudgmentLookupRun?> LatestAsync(CaseId caseId, CancellationToken ct) => inner.LatestAsync(caseId, ct);
        public Task<bool> SaveAsync(JudgmentLookupRun run, string leaseOwner, CancellationToken ct) =>
            Interlocked.Decrement(ref _failures) >= 0 ? throw new IOException("disk") : inner.SaveAsync(run, leaseOwner, ct);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void The_judgments_of_one_lookup_are_as_many_as_one_read_takes(int most, bool taken) =>
        Assert.Equal(taken ? null : "JudgmentLookup:MaxJudgments must be 1 to 500.", Record.Exception(new JudgmentLookupOptions { MaxJudgments = most }.Validate)?.Message);

    [Fact]
    public async Task A_retry_after_its_revision_was_written_records_it_and_asks_nothing_again()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock, s => new SaveFailsOnce(s));
        lookups.Finds(DocumentLookups.Judgment($"被告{LookupJobs.Name}涉嫌詐欺，遭起訴。"));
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
        await _db.HoldAsync(run.JobId, Ct, "another-worker");

        await Assert.ThrowsAsync<InvalidOperationException>(() => lookups.Job.RunAsync(LookupJobs.Attempt(run), Ct));

        Assert.Equal(LookupRunStatus.Queued, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Status);
    }

    [Fact]
    public async Task A_platform_that_never_answers_is_said_on_the_Case_which_goes_on_and_a_further_lookup_makes_it_good()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        lookups.Platform.Failure = new PlatformUnavailableException("The platform answered 503.");
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        var worker = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, _clock, lookups.Job);
        for (var round = 0; round < 5; round++) await worker.RunOnceAsync(Ct);
        Assert.Equal((LookupRunStatus.Queued, 5), ((await lookups.Store.GetAsync(run.LookupId, Ct))!.Status, lookups.Platform.Asked.Count));
        _clock.Advance(TimeSpan.FromHours(4));
        await worker.RunOnceAsync(Ct);

        var gaveUp = (await lookups.Store.GetAsync(run.LookupId, Ct))!;
        Assert.Equal((LookupRunStatus.Completed, (int?)2, 6), (gaveUp.Status, gaveUp.Revision, lookups.Platform.Asked.Count));
        Assert.Equal(["PLATFORM_NOT_ANSWERING"], (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Result.JudgmentLookup!.Incomplete);

        lookups.Platform.Failure = null;
        Assert.Equal(((int?)3, true), await lookups.LookUpAsync(caseId, Ct) is var later ? (later.Revision, later.Result!.Complete) : default);
    }

    [Fact]
    public async Task A_platform_back_within_the_wait_is_asked_and_no_attempt_was_spent()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        lookups.Platform.Failure = new PlatformUnavailableException("The platform answered 503.");
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        var worker = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 1, RetryDelay = TimeSpan.Zero }, _clock, lookups.Job);
        _clock.Advance(TimeSpan.FromHours(3));
        await worker.RunOnceAsync(Ct);

        lookups.Platform.Failure = null;
        _clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Equal(0, await worker.RunOnceAsync(Ct));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, await worker.RunOnceAsync(Ct));

        Assert.Equal(((int?)2, true), await lookups.Store.GetAsync(run.LookupId, Ct) is { } done ? (done.Revision, done.Result!.Complete) : default);
    }

    [Fact]
    public async Task A_refused_lookup_fails_the_run_and_a_rerun_completes_it()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        lookups.Platform.Failure = new PlatformRequestRejectedException("The platform refused the request with 400.");
        var caseId = await CaseAsync();
        var run = await lookups.SubmitAsync(caseId, Ct);
        var worker = new JobDispatcher(_jobs, new BatchOptions { MaxAttempts = 2, RetryDelay = TimeSpan.Zero }, _clock, lookups.Job);
        await worker.RunOnceAsync(Ct);

        var failed = (await lookups.Store.GetAsync(run.LookupId, Ct))!;
        Assert.Equal((LookupRunStatus.Failed, "EXCEPTION:PlatformRequestRejectedException", null, 1), (failed.Status, failed.Problem, failed.Result, lookups.Platform.Asked.Count));
        Assert.Equal(1, (await _cases.GetAsync(caseId, Ct))!.CurrentRevision);

        lookups.Platform.Failure = null;
        Assert.Equal(1, await _jobs.RerunAsync(run.BatchId, _clock.GetUtcNow(), Ct));
        Assert.Equal((LookupRunStatus.Queued, null), ((await lookups.Store.GetAsync(run.LookupId, Ct))!.Status, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Problem));
        await worker.RunOnceAsync(Ct);

        Assert.Equal(LookupRunStatus.Completed, (await lookups.Store.GetAsync(run.LookupId, Ct))!.Status);
    }

    [Fact]
    public async Task A_lookup_job_on_a_host_without_a_lookup_fails_its_run_as_JOB_NOT_ON_THIS_HOST()
    {
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock);
        var run = await lookups.SubmitAsync(await CaseAsync(), Ct);

        Assert.Equal(1, await new JobDispatcher(_jobs, new BatchOptions(), _clock).RunOnceAsync(Ct));

        var failed = (await lookups.Store.GetAsync(run.LookupId, Ct))!;
        Assert.Equal((LookupRunStatus.Failed, "JOB_NOT_ON_THIS_HOST"), (failed.Status, failed.Problem));
    }
}
