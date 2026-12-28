using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Tests.Synthetic;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.SplitCases;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitDocumentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ManualTimeProvider _clock = new(T0);

    private sealed class FixedJudge(string party, PagePartyKind kind) : IPageJudge
    {
        public string Version => "fake:0123456789ab";

        public Task<PageJudgeAnswer?> JudgeAsync(string text, TimeSpan timeout, CancellationToken ct) => Task.FromResult<PageJudgeAnswer?>(new(PageCategory.Crime, false, [new(party, kind)]));
    }

    private Action<IServiceCollection> Reading(WebStub site, FixedJudge judge) => s =>
        s.AddSingleton<TimeProvider>(_clock).AddSite(site, _clock).AddSingleton<IPageJudge>(judge).AddSingleton<PageJudging>();

    private static async Task<(string CaseId, string DocumentId)> DocumentCaseAsync(HttpClient client, string subjectRef, IReadOnlyDictionary<string, string> files)
    {
        var receipt = (await client.PostAsJsonAsync("/api/v1/documents", new { urls = new List<string> { "https://news.example.test/split/1" } }, Ct).JsonAsync()).NodeAt("documents/0/receipt");
        Assert.Equal("PENDING", receipt.At("status"));
        var documentId = receipt.At("documentId")!;
        await client.UntilAsync($"/api/v1/documents/{documentId}", p => p.At("status") == "READ");
        return (await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef, triggerEventId = "evt-page", files, documentIds = new[] { documentId } }, Ct).CreatedIdAsync(), documentId);
    }

    private async Task<T> ThroughThePlatformAsync<T>(ApiHost bank, Action<IServiceCollection> reading, Func<HttpClient, Task<T>> act)
    {
        await using var platform = new PlatformHost(reading);
        await using var split = bank.OnPlatform(platform.Server.CreateHandler()).With(s => s.AddSingleton<TimeProvider>(_clock));
        using var client = split.CreateClient();
        var made = await act(client);
        Assert.Equal((0L, 0L), (await split.CountAsync("document"), await split.CountAsync("job WHERE job_type = 'FETCH_PAGE'")));
        return made;
    }

    private async Task<AnalysisRecord> SameOnBothAsync(IReadOnlyDictionary<string, string> files, Action<IServiceCollection> reading, Func<HttpClient, string, Task>? onSplit = null)
    {
        await using var bank = new ApiHost();
        var (splitId, documentId) = await ThroughThePlatformAsync(bank, reading, async client =>
        {
            var made = await DocumentCaseAsync(client, "s-split-page", files);
            if (onSplit is not null) await onSplit(client, made.DocumentId);
            return made;
        });

        await using var one = bank.With(reading);
        using var inProcess = one.CreateClient();
        var (oneId, sameDocumentId) = await DocumentCaseAsync(inProcess, "s-one-page", files);
        Assert.Equal(documentId, sameDocumentId);
        var (analysis, inOne) = (await one.AnalysisAsync(splitId), await one.AnalysisAsync(oneId));
        AssertSame(inOne.Result, analysis.Result);
        AssertSame(inOne.Explanation, analysis.Explanation);
        AssertSame(inOne.Lineage!.Documents!.Select(use => use.NewsModelStanding is null ? use : use with { NewsModelStanding = ModelStanding.Unknown }), analysis.Lineage!.Documents);
        Assert.Equal(inOne.Lineage.NewsModelVersion, analysis.Lineage.NewsModelVersion);
        var (store, snapshot) = (one.Services.GetRequiredService<ICaseStore>(), DocumentSnapshots.FileName(DocumentId.Parse(documentId)));
        Assert.Equal((await store.LatestInputAsync(new(oneId), Ct))![snapshot], (await store.LatestInputAsync(new(splitId), Ct))![snapshot]);
        return analysis;
    }

    [Fact]
    public async Task A_document_kept_by_the_platform_gives_a_Case_what_the_one_application_gives_and_the_bank_keeps_no_document()
    {
        var customer = SyntheticCaseGenerator.Generate()[0];
        var name = customer.Subject.Names[0];
        var model = new FakeNewsModel(new Dictionary<string, string> { [name] = "PER-Suspect", ["張文華"] = "PER-Suspect" }, (name, "起訴", "Indictment", 0.9f));
        var reading = Reading(ArticleSite.Of(ArticleSite.Indicted(name), "證人張文華到庭。"), new(name, PagePartyKind.Person)) + (s => s.AddSingleton<INewsModel>(model));

        var analysis = await SameOnBothAsync(customer.Files, reading, async (client, documentId) =>
        {
            var full = await client.GetNodeAsync($"/api/v1/documents/{documentId}?view=full");
            Assert.Equal(("READ", null, null), (full.At("status"), full.At("jobId"), full.At("batchId")));
            Assert.Equal($$"""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"{{name}}","kind":"PERSON"}],"version":"fake:0123456789ab"}""",
                full["pageJudgment"]!.ToJsonString(Unescaped));
            var shortId = documentId[..16];
            await client.GetAsync($"/api/v1/documents/{shortId}", Ct).JsonAsync(HttpStatusCode.NotFound);
            var unusable = await client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-old-id", triggerEventId = "evt-page", files = customer.Files, documentIds = new[] { shortId } }, Ct)
                .JsonAsync(HttpStatusCode.BadRequest);
            Assert.Equal(("/api/v1/codes/DOCUMENT_UNUSABLE", shortId, "NOT_FOUND"), (unusable.At("type"), unusable.At("errors/0/documentId"), unusable.At("errors/0/status")));
        });

        AssertJudgedKeyDocumentOf(name, analysis);
        Assert.Equal(("ner:test ev:test", ModelStanding.Unknown), Assert.Single(analysis.Lineage!.Documents!) is var use ? (use.NewsModelVersion, use.NewsModelStanding) : default);
    }

    private static void AssertJudgedKeyDocumentOf(string name, AnalysisRecord analysis)
    {
        var document = Assert.Single(analysis.Result.Documents!);
        var key = $"WEB:{document.DocumentId}-1";
        Assert.Contains(analysis.Result.Alerts, h => h.Profile.ProfileKey.ToString() == key);
        Assert.NotNull(Assert.Single(analysis.Explanation.Alerts.Single(h => h.ProfileKey.ToString() == key).NewsDigests).Model);
        Assert.Equal((PageCategory.Crime, PageTier.Key, name), (document.PageJudgment!.Category!.Value, document.PageJudgment.Tier!.Value, Assert.Single(document.PageJudgment.Parties).Name));
    }

    [Fact]
    public async Task A_firm_a_document_names_is_a_legal_person_s_alert_the_same_through_the_platform_as_in_one_application()
    {
        var reading = Reading(ArticleSite.Of("〔本報記者／臺北報導〕鼎盛資產管理公司涉嫌違法吸金，遭臺北地檢署提起公訴。"), new("鼎盛資產管理公司", PagePartyKind.Firm));

        var analysis = await SameOnBothAsync(ListSearchFiles.Case("鼎盛資產管理股份有限公司", taxId: "12345675"), reading);

        var document = Assert.Single(analysis.Result.Documents!);
        var firm = Assert.Single(document.Firms!);
        Assert.Equal(($"WEB:{document.DocumentId}-F1", "鼎盛資產管理公司", OrganisationNameLevel.Stem, (int?)6, true),
            (firm.ProfileKey.ToString(), firm.Name, firm.NameStatus, firm.StemLength, firm.Candidate));
        var alert = Assert.Single(analysis.Result.Alerts);
        Assert.Equal((firm.ProfileKey, IdentityDecision.Review, ScreeningAssessment.Review, (ReviewPriority?)ReviewPriority.Normal), (alert.Profile.ProfileKey, alert.Identity.Decision, alert.PairResult, alert.ReviewPriority));
        Assert.Equal(["ENTITY_NAME_AGREEMENT"], alert.Identity.ReasonCodes);
        Assert.Equal(["DOCUMENT_FIRM_STAGE_NOT_READ"], Assert.Single(alert.Conditions).ReasonCodes);
        Assert.StartsWith($"收到網頁的公司 {firm.ProfileKey}", Assert.Single(analysis.Explanation!.Alerts).Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_pending_under_a_job_dead_lettered_on_the_bank_host_with_a_platform_fails_with_the_job_s_code()
    {
        const string url = "https://127.0.0.1/left-behind", at = "2026-01-01T00:00:00.0000000Z";
        await using var bank = new ApiHost();
        await using var split = bank.OnPlatform(new FailingPlatform());
        var db = split.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>();
        await using var c = await db.OpenAsync(Ct);
        var documentId = DocumentId.Of(url).ToString();
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO document (document_id, canonical_url, status, requested_at, job_id, batch_id) VALUES (@documentId, @url, 'PENDING', @at, 'j-left', 'b-left')",
            new { documentId, url, at });
        await Dapper.SqlMapper.ExecuteAsync(c, db.Sql["Job.Enqueue"],
            new { jobId = "j-left", jobType = "FETCH_PAGE", batchId = "b-left", idempotencyKey = $"FETCH_PAGE:{documentId}:2026-01-01", caseId = (string?)null, payload = "{}", now = at });

        var document = await Wait.UntilAsync(() => Dapper.SqlMapper.QuerySingleAsync<(string Status, string? Problem)>(c, "SELECT status, problem FROM document WHERE document_id = @documentId", new { documentId }),
            p => p.Status != "PENDING", "the page behind the dead job", Ct);

        Assert.Equal(("FAILED", "JOB_NOT_ON_THIS_HOST"), document);
    }
}
