using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseDocumentsService))]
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

        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Three_hundred_urls_are_one_submit_and_one_read_never_a_call_a_url()
    {
        var counted = new Counted(_documents);
        var service = Service(counted);

        var caseId = await CreateAsync(Enumerable.Range(1, 300), service);

        Assert.Equal(["submit 300", "read 300 waiting 0 s"], counted.Calls);
        var job = await PayloadAsync();
        Assert.Equal(Enumerable.Range(1, 300).Select(Id), job.DocumentIds);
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
    public async Task A_retry_after_a_failed_completion_write_names_the_revision_the_first_attempt_wrote(bool settlesBetween, string outcome)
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

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, (int?)2, 2), (done.Status, done.CaseId, done.AnalysisRevision, await CurrentRevisionAsync(caseId)));
        Assert.Equal([(Id(1), outcome)], Requested(await RevisionAsync(caseId, 2)));
        Assert.Equal(2, (await _service.JobAsync(caseId, Ct))!.Revision);
    }

    private Task<CaseRecord?> ReplaceInputAsync(CaseId caseId) => _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(ListSearchFiles.Case(Name)), Ct, ListSearchFiles.Case(Name));

    [Fact]
    public async Task A_case_whose_input_was_replaced_while_the_job_waited_takes_the_documents_into_its_latest_input()
    {
        Serve(1);
        var caseId = await CreateAsync([1]);
        var job = await PayloadAsync();
        await Assert.ThrowsAsync<DocumentsPendingException>(() => _service.RunAsync(job, NoWrite, lastAttempt: false, Ct));
        await ReplaceInputAsync(caseId);
        Assert.Null((await RevisionAsync(caseId, 2)).Result.RequestedDocuments);

        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal((JobStatus.Succeeded, 3), (done.Status, done.AnalysisRevision));
        var third = await RevisionAsync(caseId, 3);
        Assert.Equal([(Id(1), Pinned)], Requested(third));
        Assert.Equal([Id(1)], Read(third));
        string[] expected = [.. ListSearchFiles.Case(Name).Keys, DocumentSnapshots.FileName(Id(1)), Contracts.Cases.CaseFiles.RequestedDocuments.FileName];
        Assert.Equal(expected.Order(StringComparer.Ordinal), (await _cases.LatestInputAsync(caseId, Ct))!.Keys.Order(StringComparer.Ordinal));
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
        public Task<CaseRecord> CreateAsync(CaseRecord record, CancellationToken ct) => inner.CreateAsync(record, ct);
        public Task<bool> AcceptAnalysisAsync(CaseRecord accepted, AnalysisRecord analysis, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(accepted, analysis, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) => inner.SearchAsync(query, after, limit, ct);
    }

    [Fact]
    public async Task A_revision_written_between_the_jobs_reads_refuses_its_write_and_the_next_attempt_writes_on_the_newer_input()
    {
        Serve(1);
        var racing = new WriteAfterCaseRead(_cases);
        var service = Service(_documents, racing);
        var caseId = await CreateAsync([1], service);
        await HoldAsync(JobTypes.PinCaseDocuments);
        await Worker(service).RunOnceAsync(Ct);
        var job = await PayloadAsync();
        racing.Arm(() => ReplaceInputAsync(caseId));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => service.RunAsync(job, NoWrite, lastAttempt: false, Ct));
        Assert.Equal(2, await CurrentRevisionAsync(caseId));

        Assert.Equal(3, await service.RunAsync(job, NoWrite, lastAttempt: false, Ct));
        Assert.Equal([Id(1)], Read(await RevisionAsync(caseId, 3)));
    }
}
