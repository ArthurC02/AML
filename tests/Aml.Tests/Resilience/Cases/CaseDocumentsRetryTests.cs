using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseDocumentsService))]
public sealed class CaseDocumentsRetryTests : CaseDocumentsTestBase
{
    private sealed class Counted(IPublicDocuments inner) : IPublicDocuments
    {
        public List<string> Calls { get; } = [];

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
        {
            Calls.Add($"submit {canonicalUrls.Count}");
            return inner.SubmitAsync(canonicalUrls, ct);
        }

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct)
        {
            Calls.Add($"read {documentIds.Count} waiting {wait.TotalSeconds} s");
            return inner.GetAllAsync(documentIds, wait, ct);
        }
    }

    [Fact]
    public async Task Three_hundred_urls_are_one_submit_and_one_read_never_a_call_a_url()
    {
        var counted = new Counted(_documents);
        var service = Service(counted);

        var caseId = await CreateAsync(Enumerable.Range(1, 300), service);

        Assert.Equal(["submit 300", "read 300 waiting 0 s"], counted.Calls);
        var job = await PayloadAsync();
        Assert.Equal(Enumerable.Range(1, 300).Select(n => (Id(n), Pending)), Requested(await RevisionAsync(caseId, 1)));
        Assert.DoesNotContain(Host, await StoredPayloadAsync(), StringComparison.Ordinal);

        var pending = await Assert.ThrowsAsync<DocumentsPendingException>(() => service.RunAsync(job, NoWrite, lastAttempt: false, Ct));

        Assert.Equal(CaseDocumentsService.DocumentsPending, pending.Message);
        Assert.Equal(["submit 300", "read 300 waiting 0 s", "read 300 waiting 0 s"], counted.Calls);
        Assert.Equal(1, await CurrentRevisionAsync(caseId));
    }

    private async Task FailToCompleteAsync(CaseId caseId, JobDispatcher failing)
    {
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow());
        Assert.Equal(1, await failing.RunOnceAsync(Ct));
        var job = (await JobAsync(caseId))!;
        Assert.Equal((JobStatus.Running, 2), (job.Status, await CurrentRevisionAsync(caseId)));
        _clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal((1, 0), await _jobs.ReclaimExpiredAsync(3, _clock.GetUtcNow(), _clock.GetUtcNow(), Ct));
    }

    [Theory]
    [InlineData(false, Pinned)]
    [InlineData(true, "PENDING DOCUMENT_NOT_SETTLED")]
    public async Task A_retry_after_a_failed_completion_write_finds_its_revision_written_and_writes_no_second_one(bool settlesBetween, string outcome)
    {
        Serve(1);
        var caseId = await CreateAsync([1]);
        await HoldAsync(JobTypes.PinCaseDocuments);
        if (settlesBetween)
        {
            await HoldAsync(JobTypes.FetchPage);
            _clock.Advance(TimeSpan.FromMinutes(60));
        }
        else await Worker().RunOnceAsync(Ct);
        var failing = Worker(queue: new ScriptedQueue(_jobs, completeFailures: 1));
        await FailToCompleteAsync(caseId, failing);
        await HoldAsync(JobTypes.PinCaseDocuments);
        await DueAsync(JobTypes.FetchPage, _clock.GetUtcNow());
        await Worker().RunOnceAsync(Ct);
        Assert.Equal(DocumentStatus.Read, (await _documents.GetAsync(Id(1), Ct))!.Status);
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow());

        var done = await RunUntilDoneAsync(failing, caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, await CurrentRevisionAsync(caseId)));
        Assert.Equal([(Id(1), outcome)], Requested(await RevisionAsync(caseId, 2)));
    }

    private Task<CaseRecord?> ReplaceInputAsync(CaseId caseId, IReadOnlyDictionary<string, string>? files = null) =>
        _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files ?? ListSearchFiles.Case(Name)), Ct, files ?? ListSearchFiles.Case(Name));

    private async Task AskAgainAsync(CaseId caseId, params int[] urls)
    {
        var received = await _service.ReceiveAsync(caseId, urls.Select(Url), Ct);
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary();
        await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(files), Ct, files);
    }

    [Fact]
    public async Task A_page_the_replaced_input_no_longer_asks_for_does_not_come_back()
    {
        Serve(1);
        var caseId = await CreateAsync([1]);
        var job = await PayloadAsync();
        await Assert.ThrowsAsync<DocumentsPendingException>(() => _service.RunAsync(job, NoWrite, lastAttempt: false, Ct));
        await ReplaceInputAsync(caseId);

        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, await CurrentRevisionAsync(caseId)));
        var latest = await RevisionAsync(caseId, 2);
        Assert.Equal((null, null), (latest.Result.RequestedDocuments, latest.Result.Documents));
        Assert.Equal(ListSearchFiles.Case(Name).Keys.Order(StringComparer.Ordinal), (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_page_asked_for_later_waits_its_own_time_out()
    {
        Serve(2);
        var caseId = await CreateAsync([1]);
        await HoldAsync(JobTypes.PinCaseDocuments);
        _clock.Advance(TimeSpan.FromMinutes(59));
        await AskAgainAsync(caseId, 2);
        await HoldAsync(JobTypes.FetchPage);

        _clock.Advance(TimeSpan.FromMinutes(59));
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow());
        await Worker().RunOnceAsync(Ct);
        Assert.Equal((JobStatus.Pending, CaseDocumentsService.DocumentsPending, 2), ((await JobAsync(caseId))!.Status, (await JobAsync(caseId))!.ErrorCode, await CurrentRevisionAsync(caseId)));

        _clock.Advance(TimeSpan.FromMinutes(1));
        await RunUntilDoneAsync(Worker(), caseId);
        Assert.Equal([(Id(2), "PENDING DOCUMENT_NOT_SETTLED")], Requested(await RevisionAsync(caseId, 3)));
    }

    [Fact]
    public async Task A_page_asked_for_while_the_earlier_job_is_finishing_has_a_job_of_its_own()
    {
        Serve(1, 2);
        var caseId = await CreateAsync([1]);
        var earlier = (await JobAsync(caseId))!.JobId;
        await HoldAsync(JobTypes.PinCaseDocuments);
        await Worker().RunOnceAsync(Ct);
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow());
        var finishing = new ScriptedQueue(_jobs);
        finishing.BeforeComplete(async () =>
        {
            Assert.Equal((2, JobStatus.Running), (await CurrentRevisionAsync(caseId), (await JobAsync(caseId))!.Status));
            await AskAgainAsync(caseId, 1, 2);
        });

        await Worker(queue: finishing).RunOnceAsync(Ct);
        Assert.Equal([(Id(1), Pinned), (Id(2), Pending)], Requested(await RevisionAsync(caseId, 3)));
        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.NotEqual(earlier, done.JobId);
        Assert.Equal((JobStatus.Succeeded, 4), (done.Status, await CurrentRevisionAsync(caseId)));
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(await RevisionAsync(caseId, 4)));
    }

    [Fact]
    public async Task A_revision_that_leaves_a_page_pending_is_not_written_without_its_job()
    {
        var caseId = await CreateAsync([]);
        await using (var c = await _db.OpenAsync(Ct))
            await c.ExecuteAsync("CREATE TRIGGER stop BEFORE INSERT ON job WHEN NEW.job_type = 'PIN_CASE_DOCUMENTS' BEGIN SELECT RAISE(ABORT, 'stopped'); END");

        await Assert.ThrowsAnyAsync<Exception>(() => AskAgainAsync(caseId, 1));

        Assert.Equal((1, null), (await CurrentRevisionAsync(caseId), await JobAsync(caseId)));
    }

    private sealed class WriteAfterCaseRead(ICaseStore inner) : ICaseStore
    {
        private Func<Task>? _pending;

        public void Arm(Func<Task> writeOnce) => _pending = writeOnce;

        public async Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct)
        {
            var read = await inner.GetAsync(caseId, ct);
            if (Interlocked.Exchange(ref _pending, null) is { } write) await write();
            return read;
        }

        public Task<IReadOnlyDictionary<string, string>?> LatestInputAsync(CaseId caseId, CancellationToken ct) => inner.LatestInputAsync(caseId, ct);
        public Task<CaseRecord> CreateAsync(CaseRecord record, NewJob analysis, CancellationToken ct) => inner.CreateAsync(record, analysis, ct);
        public Task<CaseStanding?> GetStandingAsync(CaseId caseId, CancellationToken ct) => inner.GetStandingAsync(caseId, ct);
        public Task<IReadOnlyList<(long Number, CaseChange Change)>> FinishesAsync(long after, int limit, CancellationToken ct) => inner.FinishesAsync(after, limit, ct);
        public Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, RevisionInput input, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(accepted, analysis, input, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, NumberedPage page, CancellationToken ct) => inner.RevisionsAsync(caseId, page, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct) => inner.SearchAsync(query, page, ct);
    }

    [Fact]
    public async Task A_revision_written_between_the_jobs_reads_refuses_its_write_and_the_newer_revision_s_own_job_pins_the_page()
    {
        Serve(1);
        var racing = new WriteAfterCaseRead(_cases);
        var service = Service(_documents, racing);
        var caseId = await CreateAsync([1], service);
        var keptFiles = await _cases.LatestInputAsync(caseId, Ct);
        await HoldAsync(JobTypes.PinCaseDocuments);
        await Worker(service).RunOnceAsync(Ct);
        var job = await PayloadAsync();
        racing.Arm(() => ReplaceInputAsync(caseId, keptFiles));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => service.RunAsync(job, NoWrite, lastAttempt: false, Ct));
        Assert.Equal(2, await CurrentRevisionAsync(caseId));

        await service.RunAsync(job, NoWrite, lastAttempt: false, Ct);
        Assert.Equal(2, await CurrentRevisionAsync(caseId));
        await RunUntilDoneAsync(Worker(service), caseId);
        Assert.Equal(3, await CurrentRevisionAsync(caseId));
        Assert.Equal([Id(1)], Read(await RevisionAsync(caseId, 3)));
    }
}
