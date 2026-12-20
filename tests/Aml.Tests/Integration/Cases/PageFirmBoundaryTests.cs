using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The personal data boundary for a firm a pinned page names (contexts-and-boundaries.md#list-data-that-leaves-with-a-case):
/// a legal-person subject is compared with the firms of the page's judgment inside the bank, so what the bank asks of the
/// platform for the analysis is the same whether the subject's name agrees with a firm on the page or with none, and carries
/// no field of the subject. The analysis runs through the platform's readText client over a recording stub. Invented names.
/// It covers the analysis's readText request only: a search's keeping and releasing of found pages, and the pinning of
/// pages, are not exercised here (neither reads the comparison, by the code as read).
/// </summary>
[Integration(typeof(CaseService))]
public sealed class PageFirmBoundaryTests : ServiceTestBase
{
    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";
    private const string Text = "鼎盛資產管理公司涉嫌違法吸金 負責人王大明遭臺北地檢署提起公訴 宏遠投資股份有限公司亦遭搜索";
    private const string Reference = "REF-MARKER-4711";

    private static readonly PageJudgment Judgment = new(PageJudgmentStatus.Judged, PageCategory.Crime, false, PageTier.Key,
        [new("王大明", PagePartyKind.Person), new("鼎盛資產管理公司", PagePartyKind.Firm), new("宏遠投資股份有限公司", PagePartyKind.Firm)], "test:0123456789ab");

    private static readonly PageRecord Page = new(PageId, Url, PageStatus.Read, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), null, Url,
        "text/html", "吸金案起訴", new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero), "C0FFEE", Text, PageReadings.Read(PageId, Text, null, []).Persons, [],
        Judgment: Judgment);

    private static CaseInput Input(string company) =>
        new(new ScreenedSubject(SubjectRole.Customer, null, [company], null, null, ["TW"], null, Reference, null, null, [], [], PartyType: "法人"),
            [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Pages: [Page]);

    // Answers readText with no stage reading and one empty digest per text of every item (each is read for its digests only).
    private static PlatformStub Platform() => new((request, ct) =>
    {
        var items = JsonNode.Parse(request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult())!["items"]!.AsArray();
        var answer = JsonSerializer.Serialize(new
        {
            schemaVersion = 2,
            readings = items.Select(_ => (NewsStageReading?)null).ToArray(),
            digests = items.Select(i => i!["texts"]!.AsArray().Select(_ => new NewsDigestReading([], [])).ToArray()).ToArray(),
        }, AmlJson.Options);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") });
    });

    private async Task<(string Request, IReadOnlyList<string> Hits)> AnalyseAsync(string company, CaseId caseId)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var platform = Platform();
        var service = new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), stageReadings: new PlatformNewsStageReadings(PlatformStub.Client(platform), TimeSpan.FromSeconds(30), clock, PlatformStub.KnownCode));
        await service.CreateAsync($"s-{caseId}", new TriggerEventId($"e-{caseId}"), Input(company), ct, caseId: caseId);
        var (request, body) = Assert.Single(platform.Sent);
        var hits = (await _cases.GetAnalysisAsync(caseId, 1, ct))!.Result.Hits.Select(h => h.Profile.ProfileKey.ToString()).ToList();
        var headers = string.Join("|", request.Headers.Concat(request.Content!.Headers).Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
        return ($"{request.Method} {request.RequestUri} {headers} {body}", hits);
    }

    [Fact]
    public async Task What_the_platform_is_asked_is_the_same_whether_a_firm_on_the_page_resembled_the_customer_or_none_did()
    {
        const string Agrees = "鼎盛資產管理股份有限公司", AgreesWithNone = "永泰紡織股份有限公司";
        var (resembled, firmHits) = await AnalyseAsync(Agrees, new CaseId("c-firm"));
        var (none, noHits) = await AnalyseAsync(AgreesWithNone, new CaseId("c-none"));

        // The comparison ran in the bank: one firm of the page is a hit of the first subject, none of the second.
        Assert.Equal([$"WEB:{PageId}-F1"], firmHits);
        Assert.Empty(noHits);
        // The one request of each analysis is the same, every byte of it, and carries no field of either subject.
        Assert.Equal(resembled, none);
        Assert.All(new[] { Agrees, AgreesWithNone, "永泰", Reference }, marker => Assert.DoesNotContain(marker, resembled, StringComparison.Ordinal));
        // Exactly the pinned page's one person, with the page's text: the firms are not asked for.
        var body = resembled[(resembled.IndexOf('{', StringComparison.Ordinal))..];
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"items":[{"texts":["{{Text}}"],"names":["王大明"],"digestOnly":true}],"asOf":"2026-11-04"}"""), JsonNode.Parse(body)), body);
    }
}
