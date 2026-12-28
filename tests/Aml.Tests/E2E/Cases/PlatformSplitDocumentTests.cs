using System.Net.Http.Json;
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
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.SplitCases;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class PlatformSplitDocumentTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ManualTimeProvider _clock = new(T0);

    private sealed class FixedAssessor(string party, PagePartyKind kind) : IPageAssessor
    {
        public string Version => "fake:0123456789ab";

        public Task<PageAssessorAnswer?> AssessAsync(string text, TimeSpan timeout, CancellationToken ct) => Task.FromResult<PageAssessorAnswer?>(new(PageCategory.Crime, false, [new(party, kind)]));
    }

    private Action<IServiceCollection> Reading(WebStub site, FixedAssessor assessor) => s =>
        s.AddSingleton<TimeProvider>(_clock).AddSite(site, _clock).AddSingleton<IPageAssessor>(assessor).AddSingleton<PageAssessing>();

    private const string Page = "https://news.example.test/split/1";

    private static async Task<(AnalysisRecord Analysis, string Snapshot)> DocumentCaseAsync(WebApplicationFactory<Program> host, IReadOnlyDictionary<string, string> files)
    {
        using var client = host.CreateClient();
        var documents = host.Services.GetRequiredService<IPublicDocuments>();
        await documents.SubmitAsync([Page], Ct);
        await Wait.UntilAsync(async () => await documents.GetAllAsync([DocumentId.Of(Page)], TimeSpan.Zero, Ct).AnyAsync(Ct), read => read, "the page to be read", Ct);
        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", new { subjectRef = "s-page", triggerEventId = "evt-page", files, pageUrls = new[] { Page } }, Ct));
        Assert.Equal("1", (await client.FinishedCaseAsync(caseId)).At("currentRevision"));
        var input = await host.Services.GetRequiredService<ICaseStore>().LatestInputAsync(new(caseId), Ct);
        return (await host.AnalysisAsync(caseId, 1), input![DocumentSnapshots.FileName(DocumentId.Of(Page))]);
    }

    private async Task<AnalysisRecord> SameOnBothAsync(IReadOnlyDictionary<string, string> files, Action<IServiceCollection> reading)
    {
        await using var bank = new ApiHost();
        await using var platform = new PlatformHost(reading);
        await using var split = bank.OnPlatform(platform.Server.CreateHandler()).With(s => s.AddSingleton<TimeProvider>(_clock));
        var (analysis, snapshot) = await DocumentCaseAsync(split, files);
        Assert.Equal((0L, 0L), (await split.CountAsync("document"), await split.CountAsync("job WHERE job_type = 'FETCH_PAGE'")));

        await using var other = new ApiHost();
        await using var one = other.With(reading);
        var (inOne, snapshotInOne) = await DocumentCaseAsync(one, files);
        AssertSame(inOne.Result, analysis.Result);
        AssertSame(inOne.Explanation, analysis.Explanation);
        AssertSame(inOne.Lineage!.Documents!.Select(use => use.NewsModelStanding is null ? use : use with { NewsModelStanding = ModelStanding.Unknown }), analysis.Lineage!.Documents);
        Assert.Equal(inOne.Lineage.NewsModelVersion, analysis.Lineage.NewsModelVersion);
        Assert.Equal(snapshotInOne, snapshot);
        return analysis;
    }

    [Fact]
    public async Task A_document_kept_by_the_platform_gives_a_Case_what_the_one_application_gives_and_the_bank_keeps_no_document()
    {
        var customer = SyntheticCaseGenerator.Generate()[0];
        var name = customer.Subject.Names[0];
        var model = new FakeNewsModel(new Dictionary<string, string> { [name] = "PER-Suspect", ["張文華"] = "PER-Suspect" }, (name, "起訴", "Indictment", 0.9f));
        var reading = Reading(ArticleSite.Of(ArticleSite.Indicted(name), "證人張文華到庭。"), new(name, PagePartyKind.Person)) + (s => s.AddSingleton<INewsModel>(model));

        var analysis = await SameOnBothAsync(customer.Files, reading);

        AssertAssessedKeyDocumentOf(name, analysis);
        Assert.Equal(("ner:test ev:test", ModelStanding.Unknown), Assert.Single(analysis.Lineage!.Documents!) is var use ? (use.NewsModelVersion, use.NewsModelStanding) : default);
    }

    private static void AssertAssessedKeyDocumentOf(string name, AnalysisRecord analysis)
    {
        var document = Assert.Single(analysis.Result.Documents!);
        var key = $"WEB:{document.DocumentId}-1";
        Assert.Contains(analysis.Result.Alerts, h => h.Profile.ProfileKey.ToString() == key);
        Assert.NotNull(Assert.Single(analysis.Explanation.Alerts.Single(h => h.ProfileKey.ToString() == key).NewsDigests).Model);
        Assert.Equal((PageCategory.Crime, PageTier.Key, name), (document.PageAssessment!.Category!.Value, document.PageAssessment.Tier!.Value, Assert.Single(document.PageAssessment.Parties).Name));
    }

    [Fact]
    public async Task A_page_the_platform_since_reads_as_another_text_is_read_as_pinned_and_the_Case_is_settled_in_that_read()
    {
        const string name = "林志強";
        await using var platform = new PlatformHost(Reading(ArticleSite.Of(ArticleSite.Indicted(name)), new(name, PagePartyKind.Person)));
        using var inner = new HttpMessageInvoker(platform.Server.CreateHandler());
        var asked = new PlatformStub(async (request, stop) =>
        {
            if (request.RequestUri!.AbsolutePath == "/v1/readings") await ReadAgainAsync(platform);
            return await inner.SendAsync(request, stop);
        });
        await using var bank = new ApiHost();
        await using var split = bank.OnPlatform(asked).With(s => s.AddSingleton<TimeProvider>(_clock));

        var (analysis, _) = await DocumentCaseAsync(split, ListSearchFiles.Case(name));

        var readings = asked.Sent.Where(s => s.Request.RequestUri!.AbsolutePath == "/v1/readings").Select(s => s.Body).ToList();
        Assert.Equal([(true, false), (false, true)], readings.Select(body => (body.Contains("\"textHash\":", StringComparison.Ordinal), body.Contains("\"text\":", StringComparison.Ordinal))));
        var digest = Assert.Single(Assert.Single(analysis.Explanation.Alerts).NewsDigests);
        Assert.Equal((null, "INDICTMENT"), (digest.NotRead, EnumCodes.Code(Assert.Single(digest.Events).Type)));
    }

    private static async Task ReadAgainAsync(PlatformHost platform)
    {
        await using var c = new Microsoft.Data.Sqlite.SqliteConnection(platform.ConnectionString);
        Assert.Equal(1, await Dapper.SqlMapper.ExecuteAsync(c, "UPDATE document SET main_text = '更正：' || main_text"));
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(c);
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
        await Dapper.SqlMapper.ExecuteAsync(c, "INSERT INTO document (document_id, canonical_url, status, requested_at, job_id) VALUES (@documentId, @url, 'PENDING', @at, 'j-left')",
            new { documentId, url, at });
        await Dapper.SqlMapper.ExecuteAsync(c, db.Sql["Job.Enqueue"],
            new { jobId = "j-left", jobType = "FETCH_PAGE", idempotencyKey = $"FETCH_PAGE:{documentId}:2026-01-01", caseId = (string?)null, payload = "{}", now = at });

        var document = await Wait.UntilAsync(() => Dapper.SqlMapper.QuerySingleAsync<(string Status, string? Problem)>(c, "SELECT status, problem FROM document WHERE document_id = @documentId", new { documentId }),
            p => p.Status != "PENDING", "the page behind the dead job", Ct);

        Assert.Equal(("FAILED", "JOB_NOT_ON_THIS_HOST"), document);
    }
}
