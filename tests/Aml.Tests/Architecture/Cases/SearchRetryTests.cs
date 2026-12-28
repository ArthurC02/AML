using Aml.Core.Cases;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchRetryTests : SearchJobTestBase
{
    private static Exception Fault(string failure) => failure switch
    {
        "WebSearchUnavailable" => new WebSearchUnavailableException("Gemini answered 503."),
        "PlatformUnavailable" => new PlatformUnavailableException("The platform answered 501."),
        "WebSearchRejected" => new WebSearchRejectedException("Gemini refused the query with 400."),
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

        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run));
        var stored = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Queued, null, 1, 1), (stored.Status, stored.SearchedAt, stored.Queries!.Count, stored.Results!.Count));
        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => RunAsync(searches, run));
        _clock.Advance(TimeSpan.FromMinutes(61));
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run));
        Assert.Equal(_clock.GetUtcNow(), (await StoredAsync(run)).SearchedAt);
        await FetchQueuedAsync(Page);

        Assert.Equal(2, await RunAsync(searches, run));
        Assert.Equal([1, 3], provider.Queries.GroupBy(q => q).Select(q => q.Count()));
        Assert.Equal([(1, ("ALLOWED", "PINNED")), (2, ("DUPLICATE_URL", null))], (await StoredAsync(run)).Results!.Select(r => (r.Query, Outcome(r))));
    }

    [Theory]
    [InlineData("WebSearchUnavailable", 1, "PENDING", "EXCEPTION:WebSearchUnavailableException", "COMPLETED", null, "SUCCEEDED", 2)]
    [InlineData("PlatformUnavailable", 1, "PENDING", "PLATFORM_UNAVAILABLE", "COMPLETED", null, "SUCCEEDED", 2)]
    [InlineData("PlatformUnavailable", 3, "PENDING", "PLATFORM_UNAVAILABLE", "FAILED", "PLATFORM_UNAVAILABLE", "DEAD_LETTER", 3)]
    [InlineData("WebSearchRejected", 3, "DEAD_LETTER", "EXCEPTION:WebSearchRejectedException", "FAILED", "EXCEPTION:WebSearchRejectedException", "DEAD_LETTER", 1)]
    [InlineData("PlatformRequestRejected", 3, "DEAD_LETTER", "EXCEPTION:PlatformRequestRejectedException", "FAILED", "EXCEPTION:PlatformRequestRejectedException", "DEAD_LETTER", 1)]
    [InlineData("WebSearchProviderFault", 3, "DEAD_LETTER", "SEARCH_PROVIDER_FAULT", "FAILED", "SEARCH_PROVIDER_FAULT", "DEAD_LETTER", 1)]
    public async Task A_failed_search_call_is_retried_or_dead_lettered_by_its_kind(string failure, int failedCalls, string firstJob, string firstCode,
        string runStatus, string? runProblem, string lastJob, int attempts)
    {
        var calls = 0;
        var searches = Job(new(new FakeWebSearch(_ => Interlocked.Increment(ref calls) <= failedCalls ? throw Fault(failure) : FakeWebSearch.Results(Page))));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        var worker = Worker(searches);

        Assert.Equal(1, await worker.RunOnceAsync(Ct));
        var first = await JobOfAsync(run);
        Assert.Equal((firstJob, firstCode, 1), (EnumCodes.Code(first.Status), first.ErrorCode, first.AttemptCount));

        var done = await RunUntilSettledAsync(worker, run);
        Assert.Equal((runStatus, runProblem), (EnumCodes.Code(done.Status), done.Problem));
        var job = await JobOfAsync(run);
        Assert.Equal((lastJob, attempts), (EnumCodes.Code(job.Status), job.AttemptCount));
    }

    [Fact]
    public async Task A_missing_stage_answer_defers_the_search_job_as_STAGE_NO_ANSWER()
    {
        await ReadAsync(Page);
        var reads = 0;
        var searches = Job(new(FakeWebSearch.Finding(Page)) { ReadCase = files => ++reads == 1 ? TxtCaseReader.ReadFiles(files) : throw new StageAnswerMissingException() });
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
