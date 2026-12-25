using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Dapper;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseDocumentsService))]
public sealed class CaseDocumentsRetryTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly DocumentStore _documentStore;
    private readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);

    public CaseDocumentsRetryTests() => _documentStore = new DocumentStore(_db);

    private static string Url(int n) => $"https://{Host}/a/{n}";

    private static DocumentId Id(int n) => DocumentId.Of(Url(n));

    private void Serve(params int[] documents)
    {
        foreach (var n in documents)
        {
            var text = $"〔本報記者／臺北報導〕被告{Name}涉嫌詐欺，遭臺北地檢署提起公訴（第 {n} 則）。";
            _web[Url(n)] = new PageFetch(Url(n), "text/html", DocumentSnapshots.TextHash(text), "標題", text);
        }
    }

    private LocalDocuments Documents() => new(_documentStore, (url, _) => Task.FromResult(_web.TryGetValue(url.AbsoluteUri, out var fetch) ? fetch
        : new PageFetch(url.AbsoluteUri, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)), _clock);

    private CaseDocumentsService CaseDocuments(IPublicDocuments documents, ICaseStore? cases = null) =>
        new(_jobs, cases ?? _cases, _caseService, documents, new TxtCaseReader(), new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);

    private JobDispatcher Worker(LocalDocuments documents, CaseDocumentsService caseDocuments, IJobStore? queue = null) =>
        new(queue ?? _jobs, new BatchOptions { MaxAttempts = 3, RetryDelay = TimeSpan.Zero }, _clock,
            new CaseAnalysisJob(_caseService, new TxtCaseReader(), caseDocuments), documents.Fetcher, caseDocuments);

    private async Task<CaseId> CreateAsync(CaseDocumentsService caseDocuments, IReadOnlyList<string> urls, CancellationToken ct)
    {
        var received = (await caseDocuments.ReceiveAsync([PageUrls.Read(urls)], ct))[0];
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary(f => f.Key, f => f.Value);
        var created = await _caseService.CreateAsync("s-urls", new TriggerEventId("e-urls"), TxtCaseReader.ReadFiles(files), ct, files);
        await caseDocuments.QueueAsync(created.CaseId, files, ct);
        return created.CaseId;
    }

    private async Task<JobItem?> JobAsync(CaseId caseId, CancellationToken ct) => (await _jobs.GetByKeyAsync(CaseDocumentsService.IdempotencyKey(caseId), ct))?.Item;

    private async Task<JobItem> RunUntilDoneAsync(JobDispatcher worker, CaseId caseId, CancellationToken ct)
    {
        for (var round = 0; round < 6 && (await JobAsync(caseId, ct))!.Status is JobStatus.Pending or JobStatus.Running; round++) await worker.RunOnceAsync(ct);
        return (await JobAsync(caseId, ct))!;
    }

    private async Task DueAsync(string jobType, DateTimeOffset at, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET next_attempt_at = @at WHERE job_type = @jobType AND status = 'PENDING'", new { at = SqliteValues.FormatTime(at), jobType });
    }

    private async Task<CaseDocumentsJob> PayloadAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return JsonSerializer.Deserialize<CaseDocumentsJob>(await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_DOCUMENTS'"), AmlJson.Options)!;
    }

    private static (string? Status, string? Use) Outcome(RequestedDocument p) => (p.Status is { } s ? EnumCodes.Code(s) : null, p.Use is { } u ? EnumCodes.Code(u) : null);

    private async Task<AnalysisRecord> RevisionAsync(CaseId caseId, int revision, CancellationToken ct) => (await _cases.GetAnalysisAsync(caseId, revision, ct))!;

    private sealed class Counted(IPublicDocuments inner) : IPublicDocuments
    {
        public List<int> Submits { get; } = [];
        public List<(int Ids, TimeSpan Wait)> Reads { get; } = [];
        public int Gets { get; private set; }

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct)
        {
            Submits.Add(canonicalUrls.Count);
            return inner.SubmitAsync(canonicalUrls, ct);
        }

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct)
        {
            Reads.Add((documentIds.Count, wait));
            return inner.GetAllAsync(documentIds, wait, ct);
        }

        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct)
        {
            Gets++;
            return inner.GetAsync(documentId, ct);
        }

    }

    [Fact]
    public async Task Three_hundred_urls_are_one_submit_and_one_read_never_a_call_a_url()
    {
        var ct = TestContext.Current.CancellationToken;
        var counted = new Counted(Documents());
        var caseDocuments = CaseDocuments(counted);
        var urls = Enumerable.Range(1, 300).Select(Url).ToList();

        var caseId = await CreateAsync(caseDocuments, urls, ct);

        Assert.Equal([300], counted.Submits);
        Assert.Equal([(300, TimeSpan.Zero)], counted.Reads);
        var job = await PayloadAsync(ct);
        Assert.Equal(urls.Select(DocumentId.Of), job.DocumentIds);
        await using (var c = await _db.OpenAsync(ct))
            Assert.DoesNotContain(Host, await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_DOCUMENTS'"), StringComparison.Ordinal);

        var pending = await Assert.ThrowsAsync<DocumentsPendingException>(() => caseDocuments.RunAsync(job, () => Task.CompletedTask, lastAttempt: false, ct));

        Assert.Equal(CaseDocumentsService.DocumentsPending, pending.Message);
        Assert.Equal([300], counted.Submits);
        Assert.Equal([(300, TimeSpan.Zero), (300, TimeSpan.Zero)], counted.Reads);
        Assert.Equal(0, counted.Gets);
        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    [Theory]
    [InlineData(false, "READ", "PINNED")]
    [InlineData(true, "PENDING", "DOCUMENT_NOT_SETTLED")]
    public async Task A_retry_after_a_failed_completion_write_names_the_revision_the_first_attempt_wrote(bool settlesBetween, string status, string use)
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        await DueAsync(JobTypes.PinCaseDocuments, T0.AddYears(10), ct: ct);
        if (settlesBetween)
        {
            await DueAsync(JobTypes.FetchPage, T0.AddYears(10), ct: ct);
            _clock.Advance(TimeSpan.FromMinutes(60));
        }
        else await Worker(documents, caseDocuments).RunOnceAsync(ct);
        var failing = Worker(documents, caseDocuments, queue: new ScriptedQueue(_jobs, completeFailures: 1));
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow(), ct: ct);
        Assert.Equal(1, await failing.RunOnceAsync(ct));
        Assert.Equal((JobStatus.Pending, "EXCEPTION:IOException", 2), ((await JobAsync(caseId, ct))!.Status, (await JobAsync(caseId, ct))!.ErrorCode, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        await DueAsync(JobTypes.PinCaseDocuments, T0.AddYears(10), ct: ct);
        await DueAsync(JobTypes.FetchPage, _clock.GetUtcNow(), ct: ct);
        await Worker(documents, caseDocuments).RunOnceAsync(ct);
        Assert.Equal(DocumentStatus.Read, (await documents.GetAsync(Id(1), ct))!.Status);
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow(), ct: ct);

        var done = await RunUntilDoneAsync(failing, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, (int?)2, 2), (done.Status, done.CaseId, done.AnalysisRevision, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));
        Assert.Equal([(status, use)], (await RevisionAsync(caseId, 2, ct)).Result.RequestedDocuments!.Select(Outcome));
        Assert.Equal(2, (await caseDocuments.JobAsync(caseId, ct))!.Revision);
    }

    [Fact]
    public async Task A_case_whose_input_was_replaced_while_the_job_waited_takes_the_documents_into_its_latest_input()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        await Assert.ThrowsAsync<DocumentsPendingException>(async () => await caseDocuments.RunAsync(await PayloadAsync(ct), () => Task.CompletedTask, false, ct));
        var replaced = ListSearchFiles.Case(Name);
        await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(replaced), ct, replaced);
        Assert.Null((await RevisionAsync(caseId, 2, ct)).Result.RequestedDocuments);

        var done = await RunUntilDoneAsync(Worker(documents, caseDocuments), caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 3), (done.Status, done.AnalysisRevision));
        var third = await RevisionAsync(caseId, 3, ct);
        Assert.Equal([(Id(1), "READ", "PINNED")], third.Result.RequestedDocuments!.Select(p => (p.DocumentId, Outcome(p).Status, Outcome(p).Use)));
        Assert.Equal([Id(1)], third.Result.Documents!.Select(p => p.DocumentId));
        var input = (await _cases.LatestInputAsync(caseId, ct))!;
        string[] expected = [.. replaced.Keys, DocumentSnapshots.FileName(Id(1)), RequestedDocuments.FileName];
        Assert.Equal(expected.Order(StringComparer.Ordinal), input.Keys.Order(StringComparer.Ordinal));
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
        public Task<bool> AcceptAnalysisAsync(AnalysisRecord analysis, CaseStatus status, IReadOnlyDictionary<string, string>? files, CancellationToken ct) =>
            inner.AcceptAnalysisAsync(analysis, status, files, ct);
        public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => inner.GetAnalysisAsync(caseId, revision, ct);
        public Task<IReadOnlyList<RevisionLine>> RevisionsAsync(CaseId caseId, CancellationToken ct) => inner.RevisionsAsync(caseId, ct);
        public Task<IReadOnlyList<CaseRecord>> SearchAsync(CaseQuery query, (DateTimeOffset At, string Id)? after, int limit, CancellationToken ct) =>
            inner.SearchAsync(query, after, limit, ct);
    }

    [Fact]
    public async Task A_revision_written_between_the_jobs_reads_refuses_its_write_and_the_next_attempt_writes_on_the_newer_input()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var documents = Documents();
        var racing = new WriteAfterCaseRead(_cases);
        var caseDocuments = CaseDocuments(documents, racing);
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        await DueAsync(JobTypes.PinCaseDocuments, T0.AddYears(10), ct: ct);
        await Worker(documents, caseDocuments).RunOnceAsync(ct);
        var job = await PayloadAsync(ct);
        racing.Arm(async () => await _caseService.ReanalyzeAsync(caseId, TxtCaseReader.ReadFiles(ListSearchFiles.Case(Name)), ct, ListSearchFiles.Case(Name)));

        await Assert.ThrowsAsync<CaseInputSupersededException>(() => caseDocuments.RunAsync(job, () => Task.CompletedTask, false, ct));
        Assert.Equal(2, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);

        Assert.Equal((caseId, (int?)3), await caseDocuments.RunAsync(job, () => Task.CompletedTask, false, ct));
        Assert.Equal([Id(1)], (await RevisionAsync(caseId, 3, ct)).Result.Documents!.Select(p => p.DocumentId));
    }
}
