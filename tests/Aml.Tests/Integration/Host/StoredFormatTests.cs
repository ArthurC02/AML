using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(AmlJson))]
public sealed class StoredFormatTests : IDisposable
{
    private readonly TestDatabase _test = new();

    public void Dispose() => _test.Dispose();

    private const string Result = """
        {"alerts":[{"profile":{"profileKey":"DJ:79000131","names":["Wu Hao-Kuo","吳豪國"],"datesOfBirth":[],"citizenship":["TW"],"addressCountries":[],"categories":[{"category":"Sanctions Lists"}],"keywords":[],"roles":[],"relationships":[],"officialList":{"authority":"Sample Ministry of Finance","list":"Sample Sanctions List","status":"Active"},"findings":[],"sources":[],"identifications":[{"type":"PASSPORT","number":"365761738","issuingCountry":"TW","country":"TW"}],"addressLines":[],"recordType":"Person","otherIdentifiers":[],"allegationCountries":[],"residenceCountries":[],"deceased":false},"candidateRows":2,"conditions":[{"type":"SANCTION","status":"HIT","basis":"CATEGORY_MAPPING","riskCategories":[],"legalStage":"UNKNOWN","reasonCodes":[],"program":"Sample Sanctions List","jurisdiction":"Sample Ministry of Finance"}],"identity":{"evidence":{"NAME":{"group":"NAME","direction":"PREREQUISITE","status":"EXACT","strength":"NONE","isSupport":false},"GENDER":{"group":"GENDER","direction":"PREREQUISITE","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"NATIONALITY":{"group":"NATIONALITY","direction":"PREREQUISITE","status":"EXACT","strength":"NONE","isSupport":false},"DATE_OF_BIRTH":{"group":"DATE_OF_BIRTH","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"IDENTITY_DOCUMENT":{"group":"IDENTITY_DOCUMENT","direction":"SUPPORT","status":"EXACT","strength":"UNIQUE","isSupport":true},"EMPLOYMENT":{"group":"EMPLOYMENT","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false},"ADDRESS":{"group":"ADDRESS","direction":"NEUTRAL","status":"PROFILE_MISSING","strength":"NONE","isSupport":false}},"decision":"MATCH","reasonCodes":["DIRECT_DOCUMENT_MATCH","UNIQUE_IDENTIFIER_AGREEMENT"],"matchWeight":{"parameterVersion":"fs-synthetic-2-t1","total":14.448712968501118,"terms":[{"level":"NAME:EXACT","m":0.7840165721761884,"u":3.506139894853453E-05,"weight":14.448712968501118,"uSource":"NAME_STATISTICS:TW"},{"level":"NATIONALITY:EXACT","weight":0},{"level":"IDENTITY_DOCUMENT:AGREES","weight":0}]},"strongWithoutConcludingRule":false},"pairResult":"HIT","pairReasonCodes":[],"leaning":"NONE","disposition":{"recommendation":"ON_LIST","reasonCodes":["ART22_IDENTITY_MATCH"],"pendingVerifications":[],"advisory":true}}],"notEvaluatedProfiles":[],"importedDecisions":[],"schemaVersion":18}
        """;

    private const string Explanation = """
        {"alerts":[{"alertNumber":1,"screenedSubject":"客戶 吳豪國 / WU HAO-KUO","profileKey":"DJ:79000131","profileName":"Wu Hao-Kuo","matchedNames":["吳豪國","Wu Hao-Kuo"],"isRca":false,"screensRelatedParty":false,"sourceCategories":["Sanctions Lists"],"sourceConditions":[{"type":"SANCTION","status":"HIT","basis":"CATEGORY_MAPPING","riskCategories":[],"legalStage":"UNKNOWN","reasonCodes":[],"program":"Sample Sanctions List","jurisdiction":"Sample Ministry of Finance"}],"attachedNews":false,"comparison":[{"field":"中文姓名","subjectValue":"吳豪國","profileValue":"吳豪國","status":"EXACT"},{"field":"英文姓名","subjectValue":"WU HAO-KUO","profileValue":"Wu Hao-Kuo","status":"EXACT"},{"field":"國籍／所在地國家","subjectValue":"TW；所在地 TW","profileValue":"TW","status":"EXACT"},{"field":"年齡（出生日期）","subjectValue":"1990-01-14（36 歲）","status":"PROFILE_MISSING"},{"field":"性別","subjectValue":"男","status":"PROFILE_MISSING"},{"field":"證件號碼／統編","subjectValue":"PASSPORT 365****38","profileValue":"PASSPORT 365****38","status":"EXACT"},{"field":"地址","subjectValue":"臺北市中山區光明路220號","status":"PROFILE_MISSING"},{"field":"職業／任職機構","subjectValue":"服務業","status":"PROFILE_MISSING"},{"field":"其他可識別身分資訊","status":"SUBJECT_MISSING"}],"relationships":[],"support":[{"group":"IDENTITY_DOCUMENT","direction":"SUPPORT","status":"EXACT","strength":"UNIQUE","isSupport":true}],"conflicts":[],"unknownFields":["年齡（出生日期）","性別","地址","職業／任職機構","其他可識別身分資訊"],"wouldChangeIf":[],"identityDecision":"MATCH","pairResult":"HIT","pairReasonCodes":[],"leaning":"NONE","disposition":{"recommendation":"ON_LIST","reasonCodes":["ART22_IDENTITY_MATCH"],"pendingVerifications":[],"advisory":true},"reasonCodes":["DIRECT_DOCUMENT_MATCH","UNIQUE_IDENTIFIER_AGREEMENT"],"dataQualityFindings":["PLACEHOLDER_DASH:國籍 2"],"sources":[],"summary":{"internalData":"受檢對象為客戶 吳豪國 / WU HAO-KUO；出生日期 1990-01-14；國籍 TW；性別 男；證件 已提供。","externalData":"名單 DJ:79000131（Sanctions Lists）判定為 SANCTION；出生日期 未提供；國籍 TW；性別 未提供；附加新聞無。","agreementsAndDifferences":"相符：中文姓名、英文姓名、國籍／所在地國家、證件號碼／統編；衝突：無；無法比對：年齡（出生日期）、性別、地址、職業／任職機構、其他可識別身分資訊。","keyEvidenceOrGaps":"佐證：證件（IDENTITY_DOCUMENT，強度 UNIQUE）。","conclusion":"身分判斷：是同一人（MATCH），名單與受檢對象的證件號碼、類型及發證國相符；對外結果：符合（HIT）；理由：證件直接相符（DIRECT_DOCUMENT_MATCH）、唯一識別碼相符（UNIQUE_IDENTIFIER_AGREEMENT）。名單條件與身分判斷各自獨立。系統判定身分，由人員決定處置。第 22 條建議：列為名單對象（ON_LIST；第 22 條：身分相符且條件成立（ART22_IDENTITY_MATCH）），僅供參考。"},"newsDigests":[],"evidenceScore":{"note":"分數完整說明這組比對的證據：每個證據群組一列，支持、衝突與缺值（0 分）都列出，並以代碼列出分數未顯示的規則註記（作成結論的規則、否決、上限與暫停）；身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。評分權重為提案，未經核准。","identity":{"items":[{"of":"NAME","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"NONE","direction":"PREREQUISITE"},{"of":"GENDER","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"PREREQUISITE"},{"of":"NATIONALITY","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"NONE","direction":"PREREQUISITE"},{"of":"DATE_OF_BIRTH","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"},{"of":"IDENTITY_DOCUMENT","code":"UNIQUE_IDENTIFIER_AGREEMENT","points":40,"source":"OFFICIAL_LIST","reliability":1,"status":"EXACT","level":"UNIQUE","direction":"SUPPORT"},{"of":"EMPLOYMENT","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"},{"of":"ADDRESS","points":0,"source":"OFFICIAL_LIST","reliability":1,"status":"PROFILE_MISSING","level":"NONE","direction":"NEUTRAL"}],"applied":["DIRECT_DOCUMENT_MATCH"],"total":40},"conditions":[{"type":"SANCTION","items":[{"of":"SANCTION","code":"SCORE_CONDITION_BASIS","points":100,"source":"OFFICIAL_LIST","reliability":1}],"applied":[],"total":100}]}}],"schemaVersion":18}
        """;

    private const string Lineage = """
        {"inputFiles":[{"name":"a.txt","sha256":"h1"}],"profiles":[{"profileId":"79000131","origin":"CASE_FILES","contentHash":"h2"}],"sourcePolicyVersion":"p","codeCatalogVersion":"c","schemaVersion":18,"appVersion":"a","asOf":"2026-11-02","nameFrequency":[{"country":"TW","source":"s.txt","dependenceFactor":5,"maxNamesakes":100}],"matchWeightParameters":"w","scorePolicyVersion":"s"}
        """;

    [Fact]
    public async Task A_stored_revision_reads_back_as_the_same_json()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new CaseStore(_test.Db);
        var c = await store.CreateAsync(CaseRevisions.Opened("case-stored-18"), ct);
        await using (var connection = new SqliteConnection(_test.ConnectionString))
            await connection.ExecuteAsync("""
                INSERT INTO case_analysis (case_id, revision, case_result, result_json, explanation_json, lineage_json, created_at) VALUES (@id, 1, 'HIT', @r, @e, @l, '2026-11-02T00:00:00.0000000+00:00');
                INSERT INTO analysis_quality (case_id, revision, alerts, comparison_cells, missing_cells, uncertain_cells, conflict_cells, not_evaluated, findings_json) VALUES (@id, 1, 1, 9, 0, 0, 0, 0, '{}');
                """, new { id = c.CaseId.ToString(), r = Result, e = Explanation, l = Lineage });

        var read = (await store.GetAnalysisAsync(c.CaseId, 1, ct))!;

        Assert.Equal(ScreeningAssessment.Hit, read.CaseResult);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Result), JsonSerializer.SerializeToNode(read.Result, AmlJson.Options)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Explanation), JsonSerializer.SerializeToNode(read.Explanation, AmlJson.Options)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Lineage), JsonSerializer.SerializeToNode(read.Lineage, AmlJson.Options)));
    }

    private const string P1 = "1111111111111111111111111111111111111111111111111111111111111111", P2 = "2222222222222222222222222222222222222222222222222222222222222222";

    [Theory]
    [InlineData(typeof(PageJob), $$"""{"documentId":"{{P1}}","url":"https://example.test/a"}""")]
    [InlineData(typeof(SearchJob), """{"searchId":"s1"}""")]
    [InlineData(typeof(CaseWorkflowJob), """{"caseId":"c1","revision":2}""")]
    [InlineData(typeof(CaseAnalysisRequest), """{"caseId":"c1","sent":{"files":{"a.txt":"QQ=="},"searchList":true,"pageUrls":["https://example.test/a"]}}""")]
    [InlineData(typeof(CaseAnalysisRequest), """{"caseId":"c1"}""")]
    public void A_stored_job_payload_reads_back_and_writes_the_same_bytes(Type type, string payload) =>
        Assert.Equal(payload, JsonSerializer.Serialize(JsonSerializer.Deserialize(payload, type, AmlJson.Options), type, AmlJson.Options));

    [Fact]
    public void A_stored_documents_file_of_a_Case_reads_back_and_writes_the_same_bytes()
    {
        const string file = $$"""[{"documentId":"{{P1}}","status":"PENDING","askedAt":"2026-12-01T00:00:00+00:00"},{"documentId":"{{P2}}","status":"READ"}]""";
        var documents = CaseFiles.RequestedDocuments.Read(file);
        Assert.Equal([new RequestedDocument(DocumentId.Parse(P1), DocumentStatus.Pending, AskedAt: new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)), new RequestedDocument(DocumentId.Parse(P2), DocumentStatus.Read)], documents);
        Assert.Equal(file, CaseFiles.RequestedDocuments.Write(documents));
    }
}
