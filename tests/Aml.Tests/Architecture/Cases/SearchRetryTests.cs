using Aml.Core.Cases;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchRetryTests : SearchJobTestBase
{
    private static Exception Fault(string failure) => failure switch
    {
        "WebSearchUnavailable" => new WebSearchUnavailableException("Gemini answered 503."),
        "PlatformUnavailable" => new PlatformUnavailableException("The platform answered 501."),
        "PlatformRequestRejected" => new PlatformRequestRejectedException("The platform refused the request with 400."),
        _ => new WebSearchProviderFaultException("Gemini refused this host's request with 403."),
    };

    [Fact]
    public async Task A_failed_query_is_retried_without_repeating_one_already_answered()
    {
        var failures = 2;
        var provider = new FakeWebSearch(query => query.Contains("起訴", StringComparison.Ordinal) && failures-- > 0 ? throw Fault("WebSearchUnavailable") : FakeWebSearch.Results(Page));
        var searches = Job(new(provider));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        var worker = Worker(searches);

        await worker.RunOnceAsync(Ct);
        var stored = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Queued, null, 1, 1), (stored.Status, stored.SearchedAt, stored.Queries!.Count, stored.Results!.Count));
        await worker.RunOnceAsync(Ct);
        _clock.Advance(TimeSpan.FromMinutes(61));

        var done = await RunUntilSettledAsync(worker, run);
        Assert.Equal((_clock.GetUtcNow(), (int?)2, null), (done.SearchedAt, done.Revision, done.NotAsked()));
        Assert.Equal([1, 3], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal([(1, ("ALLOWED", "PINNED")), (2, ("DUPLICATE_URL", null))], (await StoredAsync(run)).Results!.Select(r => (r.Query, Outcome(r))));
    }

    [Theory]
    [InlineData("WebSearchUnavailable", "PENDING", "EXCEPTION:WebSearchUnavailableException", 0, "COMPLETED", null, "SUCCEEDED")]
    [InlineData("PlatformUnavailable", "PENDING", "PLATFORM_UNAVAILABLE", 0, "COMPLETED", null, "SUCCEEDED")]
    [InlineData("WebSearchProviderFault", "PENDING", "SEARCH_PROVIDER_FAULT", 0, "COMPLETED", null, "SUCCEEDED")]
    [InlineData("PlatformRequestRejected", "DEAD_LETTER", "EXCEPTION:PlatformRequestRejectedException", 1, "FAILED", "EXCEPTION:PlatformRequestRejectedException", "DEAD_LETTER")]
    public async Task A_failed_search_call_is_deferred_or_dead_lettered_by_its_kind(string failure, string firstJob, string firstCode, int firstAttempts,
        string runStatus, string? runProblem, string lastJob)
    {
        var calls = 0;
        var searches = Job(new(new FakeWebSearch(_ => Interlocked.Increment(ref calls) <= 3 ? throw Fault(failure) : FakeWebSearch.Results(Page))));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        var worker = Worker(searches);

        Assert.Equal(1, await worker.RunOnceAsync(Ct));
        var first = await JobOfAsync(run);
        Assert.Equal((firstJob, firstCode, firstAttempts), (EnumCodes.Code(first.Status), first.ErrorCode, first.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run);
        Assert.Equal((runStatus, runProblem), (EnumCodes.Code(done.Status), done.Problem));
        var job = await JobOfAsync(run);
        Assert.Equal((lastJob, 1), (EnumCodes.Code(job.Status), job.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_defers_the_search_job_as_STAGE_NO_ANSWER()
    {
        await ReadAsync(Page);
        var reads = 0;
        var searches = Job(new(FakeWebSearch.Finding(Page)) { ReadCase = files => ++reads <= 1 ? TxtCaseReader.ReadFiles(files) : throw new StageAnswerMissingException() });
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(2, await Worker(searches).RunOnceAsync(Ct));

        var job = await JobOfAsync(run);
        Assert.Equal((JobStatus.Pending, "STAGE_NO_ANSWER", 1), (job.Status, job.ErrorCode, job.AttemptCount));
        Assert.Equal(SearchRunStatus.Waiting, (await StoredAsync(run)).Status);
    }

    [Fact]
    public async Task An_attempt_that_lost_its_lease_sends_no_further_query()
    {
        var provider = FakeWebSearch.Finding(Page);
        var searches = Job(new(provider));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(searches, run, async () =>
        {
            if ((await StoredAsync(run)).Queries is { Count: 1 }) throw new InvalidOperationException("lease lost");
        }));

        Assert.Single(provider.Queries);
    }

    [Fact]
    public async Task A_submission_failing_after_the_provider_s_answer_repeats_no_query_and_is_said_as_not_read()
    {
        var caseId = await CaseAsync();
        var provider = FakeWebSearch.Finding(Page);
        var searches = Job(new(provider) { SubmitsTo = new ReadOnlyDocuments() });
        var run = (await searches.SubmitAsync(caseId, Ct))!;

        Assert.Equal(2, await _clock.PassUntilAsync(RunAsync(searches, run)));

        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, (int?)1), (done.Status, done.DocumentsNotRead));
        Assert.Equal([("NOT_SUBMITTED", null), ("NOT_SUBMITTED", null)], done.Results!.Select(Outcome));
        Assert.Equal([1, 1], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Result.LatestSearch);
    }
}
