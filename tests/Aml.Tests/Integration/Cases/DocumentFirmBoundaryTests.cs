using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class DocumentFirmBoundaryTests : ServiceTestBase
{
    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";
    private const string Text = "鼎盛資產管理公司涉嫌違法吸金 負責人王大明遭臺北地檢署提起公訴 宏遠投資股份有限公司亦遭搜索";
    private const string Reference = "REF-MARKER-4711";

    private static readonly PageAssessment Assessment = new(PageAssessmentStatus.Assessed, PageCategory.Crime, false, PageTier.Key,
        [new("王大明", PagePartyKind.Person), new("鼎盛資產管理公司", PagePartyKind.Firm), new("宏遠投資股份有限公司", PagePartyKind.Firm)], "test:0123456789ab");

    private static readonly DocumentRecord Record = new(DocumentId, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), null, Url,
        "text/html", "吸金案起訴", new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero), "C0FFEE", Text, DocumentReadings.Read(new(DocumentId, Text), null).Persons, [],
        PageAssessment: Assessment);

    private static CaseInput Input(string company) =>
        new(new ScreenedSubject(SubjectRole.Customer, null, [company], null, null, ["TW"], null, Reference, null, null, [], [], PartyType: "法人"),
            [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: [Record]);

    private static PlatformStub Platform() => new((request, ct) =>
    {
        var items = JsonNode.Parse(request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult())!["items"]!.AsArray();
        var answer = JsonSerializer.Serialize(new
        {
            schemaVersion = 2,
            readings = items.Select(_ => NewsStageReading.Read([Text], ["王大明"], [])).ToArray(),
            digests = items.Select(i => i!["texts"]!.AsArray().Select(_ => new NewsDigestReading([], [])).ToArray()).ToArray(),
        }, AmlJson.Options);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") });
    });

    private async Task<(string Request, IReadOnlyList<string> Alerts)> AnalyseAsync(string company, CaseId caseId)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var platform = Platform();
        var service = TestCases.Service(_cases, clock, TestCases.Reading(
            new PlatformNewsStageReadings(new(PlatformStub.Client(platform), TimeSpan.FromSeconds(30), clock), PlatformStub.KnownCode)));
        await service.CreateAsync($"s-{caseId}", new TriggerEventId($"e-{caseId}"), Input(company), ct, caseId: caseId);
        var (request, body) = Assert.Single(platform.Sent);
        var alerts = (await _cases.GetAnalysisAsync(caseId, 1, ct))!.Result.Alerts.Select(h => h.Profile.ProfileKey.ToString()).ToList();
        var headers = string.Join("|", request.Headers.Concat(request.Content!.Headers).Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
        return ($"{request.Method} {request.RequestUri} {headers} {body}", alerts);
    }

    [Fact]
    public async Task What_the_platform_is_asked_is_the_same_whether_a_firm_on_the_document_resembled_the_customer_or_none_did()
    {
        const string Agrees = "鼎盛資產管理股份有限公司", AgreesWithNone = "永泰紡織股份有限公司";
        var (resembled, firmAlerts) = await AnalyseAsync(Agrees, new CaseId("c-firm"));
        var (none, noAlerts) = await AnalyseAsync(AgreesWithNone, new CaseId("c-none"));

        Assert.Equal([$"WEB:{DocumentId}-F1"], firmAlerts);
        Assert.Empty(noAlerts);
        Assert.Equal(resembled, none);
        Assert.All(new[] { Agrees, AgreesWithNone, "永泰", Reference }, marker => Assert.DoesNotContain(marker, resembled, StringComparison.Ordinal));
        var body = resembled[(resembled.IndexOf('{', StringComparison.Ordinal))..];
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"items":[{"texts":["{{Text}}"],"names":["王大明"]}],"asOf":"2026-11-04"}"""), JsonNode.Parse(body)), body);
    }
}
