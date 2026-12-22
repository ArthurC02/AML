using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.Search;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.Host;

/// <summary>Rows written in schema version 17: each reads back and writes the same JSON.</summary>
[Integration(typeof(AmlJson))]
public sealed class StoredFormatTests : IDisposable
{
    private readonly TestDatabase _test = new();

    public void Dispose() => _test.Dispose();

    private const string Result = """
        {"hits":[{"profile":{"profileKey":"DJ:79000131","names":["Wu Hao-Kuo","吳豪國"],"datesOfBirth":[],"citizenship":["TW"],"addressCountries":[],"categories":[{"category":"Sanctions Lists"}],"keywords":[],"roles":[],"relationships":[],"officialList":{"authority":"Sample Ministry of Finance","list":"Sample Sanctions List","status":"Active"},"findings":[],"sources":[],"documents":[{"type":"PASSPORT","number":"365761738","issuingCountry":"TW","country":"TW"}],"addressLines":[],"recordType":"Person","otherIdentifiers":[],"allegationCountries":[],"residenceCountries":[],"deceased":false},"candidateRows":2,"conditions":[{"type":"SANCTION","status":"HIT","basis":"CATEGORY_MAPPING","riskCategories":[],"legalStage":"UNKNOWN","policyVersion":"source-policy-0.3","reasonCodes":[],"program":"Sample Sanctions List","jurisdiction":"Sample Ministry of Finance"}],"identity":{"evidence":{"NAME":{"group":"NAME","direction":"PREREQUISITE","status":"EXACT","strength":"NONE","isSupport":false},"GENDER":{"group":"GENDER","direction":"PREREQUISITE","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"NATIONALITY":{"group":"NATIONALITY","direction":"PREREQUISITE","status":"EXACT","strength":"NONE","isSupport":false},"DATE_OF_BIRTH":{"group":"DATE_OF_BIRTH","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"DOCUMENT":{"group":"DOCUMENT","direction":"SUPPORT","status":"EXACT","strength":"UNIQUE","isSupport":true},"EMPLOYMENT":{"group":"EMPLOYMENT","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"ADDRESS":{"group":"ADDRESS","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false}},"decision":"MATCH","reasonCodes":["DIRECT_DOCUMENT_MATCH","UNIQUE_IDENTIFIER_AGREEMENT"],"matchWeight":{"parameterVersion":"fs-synthetic-2-t1","total":14.448712968501118,"terms":[{"level":"NAME:EXACT","m":0.7840165721761884,"u":3.506139894853453E-05,"weight":14.448712968501118,"uSource":"NAME_STATISTICS:TW"},{"level":"NATIONALITY:EXACT","weight":0},{"level":"DOCUMENT:AGREES","weight":0}]},"strongWithoutConcludingRule":false},"pairResult":"HIT","pairReasonCodes":[],"leaning":"NONE","disposition":{"recommendation":"ON_LIST","reasonCodes":["ART22_IDENTITY_MATCH"],"pendingChecks":[],"advisory":true}}],"notEvaluatedProfiles":[],"importedDecisions":[],"schemaVersion":17}
        """;

    private const string Explanation = """
        {"caseResult":"HIT","hits":[{"hitNumber":1,"screenedSubject":"客戶 吳豪國 / WU HAO-KUO","profileId":"79000131","profileKey":"DJ:79000131","profileName":"Wu Hao-Kuo","matchedNames":["吳豪國","Wu Hao-Kuo"],"isRca":false,"sourceCategories":["Sanctions Lists"],"sourceConditions":[{"type":"SANCTION","status":"HIT","basis":"CATEGORY_MAPPING","riskCategories":[],"legalStage":"UNKNOWN","policyVersion":"source-policy-0.3","reasonCodes":[],"program":"Sample Sanctions List","jurisdiction":"Sample Ministry of Finance"}],"attachedNews":false,"comparison":[{"field":"中文姓名","subjectValue":"吳豪國","profileValue":"吳豪國","status":"EXACT"},{"field":"英文姓名","subjectValue":"WU HAO-KUO","profileValue":"Wu Hao-Kuo","status":"EXACT"},{"field":"國籍／所在地國家","subjectValue":"TW；所在地 TW","profileValue":"TW","status":"EXACT"},{"field":"年齡（出生日期）","subjectValue":"1990-01-14（36 歲）","status":"PROFILE_MISSING"},{"field":"性別","subjectValue":"男","status":"PROFILE_MISSING"},{"field":"證件號碼／統編","subjectValue":"PASSPORT 365****38","profileValue":"PASSPORT 365****38","status":"EXACT"},{"field":"地址","subjectValue":"臺北市中山區光明路220號","status":"PROFILE_MISSING"},{"field":"職業／任職機構","subjectValue":"服務業","status":"PROFILE_MISSING"},{"field":"其他可識別身分資訊","status":"SUBJECT_MISSING"}],"relatedParties":[],"support":[{"group":"DOCUMENT","direction":"SUPPORT","status":"EXACT","strength":"UNIQUE","isSupport":true}],"conflicts":[],"unknownFields":["年齡（出生日期）","性別","地址","職業／任職機構","其他可識別身分資訊"],"wouldChangeIf":[],"identityDecision":"MATCH","pairResult":"HIT","pairReasonCodes":[],"leaning":"NONE","disposition":{"recommendation":"ON_LIST","reasonCodes":["ART22_IDENTITY_MATCH"],"pendingChecks":[],"advisory":true},"reasonCodes":["DIRECT_DOCUMENT_MATCH","UNIQUE_IDENTIFIER_AGREEMENT"],"dataQualityFindings":["PLACEHOLDER_DASH:國籍 2"],"sources":[],"summary":{"internalData":"受檢對象為客戶 吳豪國 / WU HAO-KUO；出生日期 1990-01-14；國籍 TW；性別 男；證件 已提供。","externalData":"名單 DJ:79000131（Sanctions Lists）判定為 SANCTION；出生日期 未提供；國籍 TW；性別 未提供；附加新聞無。","agreementsAndDifferences":"相符：中文姓名、英文姓名、國籍／所在地國家、證件號碼／統編；衝突：無；無法比對：年齡（出生日期）、性別、地址、職業／任職機構、其他可識別身分資訊。","keyEvidenceOrGaps":"佐證：證件（DOCUMENT，強度 UNIQUE）。","conclusion":"身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符；對外結果：符合（HIT）；理由：證件直接相符（DIRECT_DOCUMENT_MATCH）、唯一識別碼相符（UNIQUE_IDENTIFIER_AGREEMENT）。名單條件與身分判斷各自獨立。系統判定身分，由人員決定處置。第 22 條建議：列為名單對象（ON_LIST；第 22 條：身分相符且條件成立（ART22_IDENTITY_MATCH）），僅供參考。"},"evidenceScore":{"note":"分數完整說明這組比對的證據：每個證據群組一列，支持、衝突與缺值（0 分）都列出，並以代碼列出分數未顯示的規則註記（作成結論的規則、否決、上限與暫停）；身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。評分權重為提案，未經核准。","policyVersion":"score-proposal-0.4","approval":"PROPOSED","identity":{"items":[{"of":"NAME","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"NONE","direction":"PREREQUISITE"},{"of":"GENDER","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"PREREQUISITE"},{"of":"NATIONALITY","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"NONE","direction":"PREREQUISITE"},{"of":"DATE_OF_BIRTH","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"},{"of":"DOCUMENT","code":"UNIQUE_IDENTIFIER_AGREEMENT","points":40,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"UNIQUE","direction":"SUPPORT"},{"of":"EMPLOYMENT","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"},{"of":"ADDRESS","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"}],"applied":["DIRECT_DOCUMENT_MATCH"],"total":40},"conditions":[{"type":"SANCTION","items":[{"of":"SANCTION","code":"SCORE_CONDITION_BASIS","points":100,"source":"OFFICIAL_LIST","reliability":1}],"applied":[],"total":100}]}}],"notEvaluatedProfiles":[],"importedDecisions":[],"schemaVersion":17}
        """;

    [Fact]
    public async Task A_stored_revision_reads_back_as_the_same_json()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new CaseStore(_test.Db);
        var at = new DateTimeOffset(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);
        var c = await store.CreateAsync(new CaseRecord(new CaseId("case-stored-17"), "subject-1", new TriggerEventId("evt-1"), CaseStatus.Open, 0, null, at, at), ct);
        using (var connection = new SqliteConnection(_test.ConnectionString))
            connection.Execute("INSERT INTO case_analysis (case_id, revision, case_result, result_json, explanation_json, created_at) VALUES (@id, 1, 'HIT', @r, @e, '2026-11-02T00:00:00.0000000+00:00');",
                new { id = c.CaseId.ToString(), r = Result, e = Explanation });

        var read = (await store.GetAnalysisAsync(c.CaseId, 1, ct))!;

        Assert.Equal(ScreeningAssessment.Hit, read.CaseResult);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Result), JsonSerializer.SerializeToNode(read.Result, AmlJson.Options)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Explanation), JsonSerializer.SerializeToNode(read.Explanation, AmlJson.Options)));
    }

    private const string P1 = "1111111111111111111111111111111111111111111111111111111111111111", P2 = "2222222222222222222222222222222222222222222222222222222222222222";

    [Theory]
    [InlineData(typeof(PageJob), $$"""{"pageId":"{{P1}}","url":"https://example.test/a"}""")]
    [InlineData(typeof(SearchJob), """{"searchId":"s1"}""")]
    [InlineData(typeof(CasePagesJob), $$"""{"caseId":"c1","pageIds":["{{P1}}","{{P2}}"],"requestedAt":"2026-12-01T00:00:00+00:00"}""")]
    public void A_stored_job_payload_reads_back_and_writes_the_same_bytes(Type type, string payload) =>
        Assert.Equal(payload, JsonSerializer.Serialize(JsonSerializer.Deserialize(payload, type, AmlJson.Options), type, AmlJson.Options));

    // A page id is held as its text and read back only as an id: other text in a stored payload is refused.
    [Theory]
    [InlineData(typeof(PageJob), """{"pageId":"p1","url":"https://example.test/a"}""")]
    [InlineData(typeof(CasePagesJob), """{"caseId":"c1","pageIds":["p1"],"requestedAt":"2026-12-01T00:00:00+00:00"}""")]
    public void A_stored_job_payload_whose_page_id_is_no_id_is_refused(Type type, string payload) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(payload, type, AmlJson.Options));

    [Fact]
    public void A_stored_pages_file_of_a_Case_reads_back_and_writes_the_same_bytes()
    {
        const string file = $$"""[{"pageId":"{{P1}}","status":"PENDING"},{"pageId":"{{P2}}","status":"READ"}]""";
        var pages = RequestedPages.Read(file);
        Assert.Equal([new RequestedPage(PageId.Parse(P1), PageStatus.Pending), new RequestedPage(PageId.Parse(P2), PageStatus.Read)], pages);
        Assert.Equal(file, RequestedPages.Write(pages));
    }
}
