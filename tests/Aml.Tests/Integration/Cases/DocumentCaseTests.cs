using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Documents;
using Aml.Tests.Synthetic;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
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
            : new PageFetch(Url, "text/html", DocumentRecord.TextHash(_served), "詐欺案", _served)), _clock);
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

    private static Dictionary<string, string> With(IReadOnlyDictionary<string, string> files, DocumentRecord document) =>
        new(files) { [DocumentSnapshots.FileName(document.DocumentId)] = DocumentSnapshots.Write(document) };

    [Fact]
    public async Task A_case_naming_a_read_document_has_its_matching_person_as_an_alert_and_a_reanalysis_reads_the_document_version_it_used()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = $"〔本報記者／臺北報導〕被告{Customer}涉嫌詐欺，遭臺北地檢署提起公訴。證人張文華到庭作證。";
        var document = await FetchAsync(first, ct);
        var c = await CaseNamingAsync(document, ct);

        AnalysisRecord Revision(int n) => _cases.GetAnalysisAsync(c.CaseId, n, ct).GetAwaiter().GetResult()!;
        (string Key, string Stage, string Result, string TextHash) DocumentAlert(int n) => DocumentAlertOf(Revision(n));
        Assert.Equal(($"WEB:{document.DocumentId}-1", "INDICTED", "REVIEW", DocumentRecord.TextHash(first)), DocumentAlert(1));
        Assert.Equal([(Customer, true), ("張文華", false)], Assert.Single(Revision(1).Result.Documents!).Persons.Select(p => (p.Name, p.Candidate)));
        Assert.Contains(Revision(1).Lineage!.InputFiles, f => f.Name == DocumentSnapshots.FileName(document.DocumentId));

        _clock.Advance(TimeSpan.FromDays(2));
        var second = $"〔本報記者／臺北報導〕被告{Customer}詐欺案，臺北地方法院今日宣判，判處{Customer}有期徒刑一年。";
        var changed = await FetchAsync(second, ct);
        var stored = (await _cases.LatestInputAsync(c.CaseId, ct))!;
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(stored), ct, stored);
        Assert.Equal(($"WEB:{document.DocumentId}-1", "INDICTED", "REVIEW", DocumentRecord.TextHash(first)), DocumentAlert(2));

        var again = With(stored, changed);
        await _caseService.ReanalyzeAsync(c.CaseId, TxtCaseReader.ReadFiles(again), ct, again);
        Assert.Equal(($"WEB:{document.DocumentId}-1", "CONVICTED", "REVIEW", DocumentRecord.TextHash(second)), DocumentAlert(3));

        await AssertRowNamesNoCaseAsync(document, c, ct);
    }

    private async Task<CaseRecord> CaseNamingAsync(DocumentRecord document, CancellationToken ct)
    {
        var files = With(_case.Files, document);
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
    public async Task A_stored_Case_quotes_a_sentence_of_a_page_as_the_page_writes_it()
    {
        var ct = TestContext.Current.CancellationToken;
        const string sentence = "他遭逮捕並以１０萬元交保";
        var document = await FetchAsync($"被告{Customer}涉嫌詐欺。{sentence}。", ct);

        var c = await CaseNamingAsync(document, ct);

        var digest = Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Explanation.Alerts.Single(a => a.NewsDigests.Any(d => d.Summary[0].Contains(document.Title!, StringComparison.Ordinal))).NewsDigests);
        var quote = Assert.Single(UnresolvedQuote.In(digest.Events, document.Text!));
        Assert.Equal((2, sentence), (quote.Rows.Count, quote.Place!.Text));
        Assert.EndsWith($"「{sentence}」[{digest.SourceRef}]。", digest.Summary[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_naming_the_customer_as_a_victim_is_an_alert_its_condition_does_not_hold_for()
    {
        var ct = TestContext.Current.CancellationToken;
        var document = await FetchAsync($"〔本報記者／臺北報導〕被害人{Customer}報案後，警方約談詐欺集團成員張文華，依詐欺罪嫌移送地檢署偵辦。", ct);

        var c = await CaseNamingAsync(document, ct);

        var alert = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Alerts.Single(h => h.Profile.ProfileKey.IsOfDocument);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable), (alert.Conditions[0].Status, alert.PairResult));
    }
}
