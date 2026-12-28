using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.PublicTextReading.Documents;
using Aml.Tests.Synthetic;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(DocumentPinning), typeof(CaseService))]
public sealed class DocumentCaseTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/7";

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly DocumentStore _documents;
    private readonly LocalDocuments _documentService;
    private readonly SyntheticCase _case = SyntheticCaseGenerator.Generate()[0];
    private string _served = "";

    public DocumentCaseTests()
    {
        _documents = new DocumentStore(_db);
        _documentService = new LocalDocuments(_documents, (_, _) => Task.FromResult(_served.Length == 0
            ? new PageFetch(Url, "text/html", null, null, null, DocumentProblems.RobotsDisallowed)
            : new PageFetch(Url, "text/html", DocumentSnapshots.TextHash(_served), "詐欺案", _served)), _clock);
    }

    private string Customer => _case.Subject.Names[0];

    private async Task<DocumentRecord> FetchAsync(string text, CancellationToken ct)
    {
        _served = text;
        var queued = await _documentService.SubmittedDocumentAsync(Url, transient: false, ct);
        var receipt = new DocumentReceipt(queued.DocumentId, Url, DocumentStatus.Pending, _clock.GetUtcNow());
        var job = PageFetcher.Job(receipt);
        Assert.Equal(DocumentStatus.Pending, Assert.Single(await _documents.QueueAsync([(receipt, job)], transient: false, ct)).Status);
        await _documentService.FetchAsync(new PageJob(queued.DocumentId, Url), job.JobId, lastAttempt: true, () => Task.CompletedTask, ct);
        return (await _documentService.GetAsync(queued.DocumentId, ct))!;
    }

    private static Dictionary<string, string> With(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> documents) =>
        files.Where(f => !DocumentSnapshots.IsFile(f.Key)).Concat(documents).ToDictionary(f => f.Key, f => f.Value);

    [Fact]
    public async Task A_case_naming_a_read_document_has_its_matching_person_as_an_alert_and_a_reanalysis_reads_the_document_version_it_used()
    {
        var ct = TestContext.Current.CancellationToken;
        await AssertNotReadyBeforeItIsReadAsync(ct);

        var first = $"〔本報記者／臺北報導〕被告{Customer}涉嫌詐欺，遭臺北地檢署提起公訴。證人張文華到庭作證。";
        var document = await FetchAsync(first, ct);
        var c = await CaseNamingAsync(document, ct);

        AnalysisRecord Revision(int n) => _cases.GetAnalysisAsync(c.CaseId, n, ct).GetAwaiter().GetResult()!;
        (string Key, string Stage, string Result, string TextHash) DocumentAlert(int n) => DocumentAlertOf(Revision(n));
        Assert.Equal(($"WEB:{document.DocumentId}-1", "INDICTED", "REVIEW", DocumentSnapshots.TextHash(first)), DocumentAlert(1));
        Assert.Equal([(Customer, true), ("張文華", false)], Assert.Single(Revision(1).Result.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
        Assert.Contains(Revision(1).Lineage!.InputFiles, f => f.Name == DocumentSnapshots.FileName(document.DocumentId));

        _clock.Advance(TimeSpan.FromDays(2));
        var second = $"〔本報記者／臺北報導〕被告{Customer}詐欺案，臺北地方法院今日宣判，判處{Customer}有期徒刑一年。";
        Assert.Equal(second, (await FetchAsync(second, ct)).Text);
        var stored = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(stored), ct, stored);
        Assert.Equal(($"WEB:{document.DocumentId}-1", "INDICTED", "REVIEW", DocumentSnapshots.TextHash(first)), DocumentAlert(2));

        var again = With(stored, (await _documentService.PinAsync([document.DocumentId.ToString()], ct)).Files!);
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(again), ct, again);
        Assert.Equal(($"WEB:{document.DocumentId}-1", "CONVICTED", "REVIEW", DocumentSnapshots.TextHash(second)), DocumentAlert(3));

        await AssertRowNamesNoCaseAsync(document, c, ct);
    }

    private async Task AssertNotReadyBeforeItIsReadAsync(CancellationToken ct)
    {
        var queued = await _documentService.SubmitOneAsync(Url, transient: false, ct);
        Assert.Equal([queued.DocumentId.ToString()], (await _documentService.PinAsync([queued.DocumentId.ToString()], ct)).Refused!.NotReady);
    }

    private async Task<CaseRecord> CaseNamingAsync(DocumentRecord document, CancellationToken ct)
    {
        var (pinned, refused) = await _documentService.PinAsync([document.DocumentId.ToString(), document.DocumentId.ToString()], ct);
        Assert.Null(refused);
        Assert.Equal(DocumentSnapshots.FileName(document.DocumentId), Assert.Single(pinned!.Keys));
        var files = With(_case.Files, pinned);
        return await _caseService.CreateAsync("s-page", new TriggerEventId("e-page"), TxtCaseReader.ReadFiles(files), ct, files);
    }

    private static (string Key, string Stage, string Result, string TextHash) DocumentAlertOf(AnalysisRecord r)
    {
        var alert = r.Result.Alerts.Single(h => h.Profile.ProfileKey.IsOfDocument);
        return (alert.Profile.ProfileKey.ToString(), EnumCodes.Code(alert.Conditions[0].LegalStage), EnumCodes.Code(alert.PairResult), Assert.Single(r.Lineage!.Documents!).TextHash);
    }

    private async Task AssertRowNamesNoCaseAsync(DocumentRecord document, CaseRecord c, CancellationToken ct)
    {
        await using var conn = await _db.OpenAsync(ct);
        var row = string.Join("|", (await conn.QuerySingleAsync("SELECT * FROM document WHERE document_id = @id", new { id = document.DocumentId.ToString() }) as IDictionary<string, object>)!.Values);
        Assert.DoesNotContain(c.CaseId.ToString(), row, StringComparison.Ordinal);
        Assert.DoesNotContain("s-page", row, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_unknown_refused_or_still_pending_is_not_pinned_and_says_why()
    {
        var ct = TestContext.Current.CancellationToken;
        var refused = await FetchAsync("", ct);
        var pending = await _documentService.SubmitOneAsync("https://news.example.test/b/8", transient: false, ct);

        var unknown = new string('0', 64);
        var (refusedId, pendingId) = (refused.DocumentId.ToString(), pending.DocumentId.ToString());
        var pinned = await _documentService.PinAsync([unknown, refusedId, pendingId, refusedId[..16]], ct);

        Assert.Null(pinned.Files);
        Assert.Equal([new UnusableDocument(unknown, "NOT_FOUND", null), new UnusableDocument(refusedId, "REFUSED", DocumentProblems.RobotsDisallowed),
            new UnusableDocument(refusedId[..16], "NOT_FOUND", null)], pinned.Refused!.Unusable);
        Assert.Equal([pendingId], pinned.Refused.NotReady);
    }

    [Fact]
    public async Task A_batch_item_carrying_a_pinned_document_creates_its_case_with_the_document_person_as_an_alert()
    {
        var ct = TestContext.Current.CancellationToken;
        var document = await FetchAsync($"〔本報記者／臺北報導〕被害人{Customer}報案後，警方約談詐欺集團成員張文華，依詐欺罪嫌移送地檢署偵辦。", ct);
        var files = With(_case.Files, (await _documentService.PinAsync([document.DocumentId.ToString()], ct)).Files!);
        var batch = Batches();
        var submitted = await batch.SubmitAsync([new BatchItemRequest("s-batch", "e-batch", files, [document.DocumentId.ToString()])], ct);

        Assert.Equal(2, await Dispatcher().RunOnceAsync(ct));

        var item = Assert.Single((await batch.GetAsync(submitted.BatchId, ct))!.Items);
        var alert = (await _cases.GetAnalysisAsync(item.CaseId!, 1, ct))!.Result.Alerts.Single(h => h.Profile.ProfileKey.IsOfDocument);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable), (alert.Conditions[0].Status, alert.PairResult));
    }
}
