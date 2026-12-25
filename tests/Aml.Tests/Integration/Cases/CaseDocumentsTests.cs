using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseDocumentsService))]
public sealed class CaseDocumentsTests : ServiceTestBase
{
    private const string Name = "張文華";
    private const string Host = "news.example.test";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly DocumentStore _documentStore;
    private readonly Dictionary<string, PageFetch> _web = new(StringComparer.Ordinal);

    public CaseDocumentsTests() => _documentStore = new DocumentStore(_db);

    private static string Url(int n) => $"https://{Host}/a/{n}";

    private static DocumentId Id(int n) => DocumentId.Of(Url(n));

    private static readonly DocumentId[] Both = [Id(2), Id(1)];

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

    private CaseDocumentsService CaseDocuments(IPublicDocuments documents) =>
        new(_jobs, _cases, _caseService, documents, new TxtCaseReader(), new CaseDocumentsOptions { DocumentWait = TimeSpan.Zero }, _clock);

    private JobDispatcher Worker(LocalDocuments documents, CaseDocumentsService caseDocuments, int maxAttempts = 3) =>
        new(_jobs, new BatchOptions { MaxAttempts = maxAttempts, RetryDelay = TimeSpan.Zero }, _clock,
            new CaseAnalysisJob(_caseService, new TxtCaseReader(), caseDocuments), documents.Fetcher, caseDocuments);

    private async Task<CaseId> CreateAsync(CaseDocumentsService caseDocuments, IReadOnlyList<string> urls, CancellationToken ct)
    {
        var received = (await caseDocuments.ReceiveAsync([PageUrls.Read(urls)], ct))[0];
        var files = ListSearchFiles.Case(Name).Concat(received).ToDictionary(f => f.Key, f => f.Value);
        var created = await _caseService.CreateAsync("s-urls", new TriggerEventId("e-urls"), TxtCaseReader.ReadFiles(files), ct, files);
        await caseDocuments.QueueAsync(created.CaseId, files, ct);
        return created.CaseId;
    }

    private async Task ReadAheadAsync(LocalDocuments documents, CaseDocumentsService caseDocuments, CancellationToken ct, params int[] n)
    {
        await documents.SubmitAsync([.. n.Select(Url)], transient: false, ct);
        await Worker(documents, caseDocuments).RunOnceAsync(ct);
    }

    private async Task<JobItem?> JobAsync(CaseId caseId, CancellationToken ct) => (await _jobs.GetByKeyAsync(CaseDocumentsService.IdempotencyKey(caseId), ct))?.Item;

    private async Task<JobItem> RunUntilDoneAsync(JobDispatcher worker, CaseId caseId, CancellationToken ct)
    {
        for (var round = 0; round < 6 && (await JobAsync(caseId, ct))!.Status is JobStatus.Pending or JobStatus.Running; round++) await worker.RunOnceAsync(ct);
        return (await JobAsync(caseId, ct))!;
    }

    private async Task HoldFetchAsync(string urlPart, CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        await c.ExecuteAsync("UPDATE job SET next_attempt_at = @at WHERE job_type = 'FETCH_PAGE' AND status = 'PENDING' AND payload LIKE '%' || @urlPart || '%'",
            new { at = SqliteValues.FormatTime(T0.AddYears(10)), urlPart });
    }

    private async Task<CaseDocumentsJob> PayloadAsync(CancellationToken ct)
    {
        await using var c = await _db.OpenAsync(ct);
        return JsonSerializer.Deserialize<CaseDocumentsJob>(await c.QuerySingleAsync<string>("SELECT payload FROM job WHERE job_type = 'PIN_CASE_DOCUMENTS'"), AmlJson.Options)!;
    }

    private static (string? Status, string? Use) Outcome(RequestedDocument p) => (p.Status is { } s ? EnumCodes.Code(s) : null, p.Use is { } u ? EnumCodes.Code(u) : null);

    private async Task<AnalysisRecord> RevisionAsync(CaseId caseId, int revision, CancellationToken ct) => (await _cases.GetAnalysisAsync(caseId, revision, ct))!;

    [Fact]
    public async Task Urls_whose_documents_are_all_read_are_pinned_in_the_first_revision_and_queue_no_job()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1, 2);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        await ReadAheadAsync(documents, caseDocuments, ct, 1, 2);

        var caseId = await CreateAsync(caseDocuments, [Url(1), Url(2)], ct);

        Assert.Equal(1, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
        var first = await RevisionAsync(caseId, 1, ct);
        Assert.Equal([(Id(1), "READ", "PINNED"), (Id(2), "READ", "PINNED")], first.Result.RequestedDocuments!.Select(p => (p.DocumentId, Outcome(p).Status, Outcome(p).Use)));
        Assert.Equal(Both, first.Result.Documents!.Select(p => p.DocumentId));
        Assert.All(first.Result.Documents!, p => Assert.Equal((Name, RetrievalMode.SourcePage, true), (p.Persons[0].Name, p.Persons[0].Mode, p.Persons[0].Candidate)));
        Assert.Null(await JobAsync(caseId, ct));
    }

    [Fact]
    public async Task A_document_still_being_read_comes_in_a_second_revision_once_its_fetch_ends()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1, 2);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        await ReadAheadAsync(documents, caseDocuments, ct, 1);

        var caseId = await CreateAsync(caseDocuments, [Url(1), Url(2)], ct);

        var first = await RevisionAsync(caseId, 1, ct);
        Assert.Equal([("READ", "PINNED"), ("PENDING", null)], first.Result.RequestedDocuments!.Select(Outcome));
        Assert.Equal([Id(1)], first.Result.Documents!.Select(p => p.DocumentId));
        var queued = (await JobAsync(caseId, ct))!;
        Assert.Equal((JobStatus.Pending, (CaseId?)caseId, (int?)null), (queued.Status, queued.CaseId, queued.AnalysisRevision));
        var payload = await PayloadAsync(ct);
        Assert.Equal((caseId, T0), (payload.CaseId, payload.RequestedAt));
        Assert.Equal([Id(2)], payload.DocumentIds);

        var done = await RunUntilDoneAsync(Worker(documents, caseDocuments), caseId, ct);

        Assert.Equal((JobStatus.Succeeded, (CaseId?)caseId, 2, (string?)null), (done.Status, done.CaseId, done.AnalysisRevision, done.ErrorCode));
        var second = await RevisionAsync(caseId, 2, ct);
        Assert.Equal([("READ", "PINNED"), ("READ", "PINNED")], second.Result.RequestedDocuments!.Select(Outcome));
        Assert.Equal(Both, second.Result.Documents!.Select(p => p.DocumentId));
        Assert.Equal(Both, second.Lineage!.Documents!.Select(p => p.DocumentId));
        Assert.Contains(second.Result.Hits, h => h.Profile.ProfileKey.ToString() == $"WEB:{Id(2)}-1");
    }

    private sealed class Refused(IPublicDocuments inner) : IPublicDocuments
    {
        public bool Refusing { get; set; }

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) =>
            inner.SubmitAsync(canonicalUrls, ct);

        public IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, CancellationToken ct) =>
            Refusing ? throw new Aml.Core.SharedKernel.PlatformRequestRejectedException("HTTP 400") : inner.GetAllAsync(documentIds, wait, ct);

        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => inner.GetAsync(documentId, ct);

    }

    [Fact]
    public async Task A_dead_lettered_job_names_its_batch_and_a_rerun_of_that_batch_pins_its_documents()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var documents = Documents();
        var refused = new Refused(documents);
        var caseDocuments = CaseDocuments(refused);
        var worker = Worker(documents, caseDocuments);
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        refused.Refusing = true;

        var dead = await RunUntilDoneAsync(worker, caseId, ct);

        string batchId;
        await using (var c = await _db.OpenAsync(ct))
            batchId = await c.QuerySingleAsync<string>("SELECT batch_id FROM job WHERE job_type = 'PIN_CASE_DOCUMENTS'");
        var view = (await caseDocuments.JobAsync(caseId, ct))!;
        Assert.Equal((JobStatus.DeadLetter, 1), (dead.Status, dead.AttemptCount));
        Assert.Equal(new DocumentPinningJob(dead.JobId, new BatchId(batchId), "DEAD_LETTER", null, "EXCEPTION:PlatformRequestRejectedException"), view);
        refused.Refusing = false;

        Assert.Equal(1, await Batches(_clock).RerunAsync(view.BatchId, ct));
        var done = await RunUntilDoneAsync(worker, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        Assert.Equal([(Id(1), "READ", "PINNED")], (await RevisionAsync(caseId, 2, ct)).Result.RequestedDocuments!.Select(p => (p.DocumentId, Outcome(p).Status, Outcome(p).Use)));
        Assert.Equal([Id(1)], (await RevisionAsync(caseId, 2, ct)).Result.Documents!.Select(p => p.DocumentId));
    }

    [Fact]
    public async Task A_refused_a_failed_and_a_never_settled_document_are_named_by_code_and_not_pinned()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        _web[Url(3)] = new PageFetch(Url(3), null, null, null, null, DocumentProblems.Unreachable, Retryable: true);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        var worker = Worker(documents, caseDocuments, maxAttempts: 1);
        var caseId = await CreateAsync(caseDocuments, [Url(1), Url(2), Url(3), Url(4)], ct);
        Assert.Equal([("PENDING", null), ("PENDING", null), ("PENDING", null), ("PENDING", null)], (await RevisionAsync(caseId, 1, ct)).Result.RequestedDocuments!.Select(Outcome));
        await HoldFetchAsync("/a/4", ct);

        await worker.RunOnceAsync(ct);
        await worker.RunOnceAsync(ct);
        Assert.Equal((JobStatus.Pending, CaseDocumentsService.DocumentsPending, 1), ((await JobAsync(caseId, ct))!.Status, (await JobAsync(caseId, ct))!.ErrorCode, (await _cases.GetAsync(caseId, ct))!.CurrentRevision));

        _clock.Advance(TimeSpan.FromMinutes(60));
        var done = await RunUntilDoneAsync(worker, caseId, ct);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        var second = await RevisionAsync(caseId, 2, ct);
        Assert.Equal([("READ", "PINNED"), ("REFUSED", "DOCUMENT_NOT_READ"), ("FAILED", "DOCUMENT_NOT_READ"), ("PENDING", "DOCUMENT_NOT_SETTLED")],
            second.Result.RequestedDocuments!.Select(Outcome));
        Assert.Equal([Id(1), Id(2), Id(3), Id(4)], second.Result.RequestedDocuments!.Select(p => p.DocumentId));
        Assert.Equal([Id(1)], second.Result.Documents!.Select(p => p.DocumentId));
        Assert.Equal([Id(1)], second.Lineage!.Documents!.Select(p => p.DocumentId));
    }

    [Fact]
    public async Task The_job_run_twice_writes_one_revision()
    {
        var ct = TestContext.Current.CancellationToken;
        Serve(1);
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        var done = await RunUntilDoneAsync(Worker(documents, caseDocuments), caseId, ct);
        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));

        var again = await caseDocuments.RunAsync(await PayloadAsync(ct), () => Task.CompletedTask, lastAttempt: true, ct);

        Assert.Equal((caseId, (int?)2), again);
        Assert.Equal(2, (await _cases.GetAsync(caseId, ct))!.CurrentRevision);
    }

    [Theory]
    [InlineData("\"c1\"", false)]
    [InlineData("null", true)]
    public async Task A_job_naming_no_document_or_no_case_is_dead_lettered_as_an_invalid_payload(string caseId, bool namesDocument)
    {
        var documentIds = namesDocument ? $"\"{Id(1)}\"" : "";
        var ct = TestContext.Current.CancellationToken;
        var documents = Documents();
        var caseDocuments = CaseDocuments(documents);
        await _jobs.EnqueueAsync("j1", JobTypes.PinCaseDocuments, "b1", "k1", $"{{\"caseId\":{caseId},\"documentIds\":[{documentIds}],\"requestedAt\":\"{T0:O}\"}}", T0, ct);

        Assert.Equal(1, await Worker(documents, caseDocuments).RunOnceAsync(ct));

        var item = Assert.Single(await _jobs.ListItemsAsync(new("b1"), ct));
        Assert.Equal((JobStatus.DeadLetter, JobOutcome.InvalidPayload, 1), (item.Status, item.ErrorCode, item.AttemptCount));
    }

    [Fact]
    public async Task A_job_stored_without_a_batch_is_no_document_reading_job_of_the_case()
    {
        var ct = TestContext.Current.CancellationToken;
        var caseDocuments = CaseDocuments(Documents());
        var caseId = await CreateAsync(caseDocuments, [Url(1)], ct);
        Assert.NotNull(await caseDocuments.JobAsync(caseId, ct));
        await _db.WriteAsync((c, tx) => c.ExecuteAsync(new CommandDefinition(
            "UPDATE job SET batch_id = NULL WHERE job_type = 'PIN_CASE_DOCUMENTS'", transaction: tx, cancellationToken: ct)), ct);

        Assert.Null(await caseDocuments.JobAsync(caseId, ct));
        Assert.NotNull(await JobAsync(caseId, ct));
    }

}
