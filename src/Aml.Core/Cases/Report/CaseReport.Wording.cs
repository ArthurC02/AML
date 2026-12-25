using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private const string Join = "；";

    private static string YesNo(bool value) => value ? "是" : "否";

    private static string LabelledCode(string label, string? code) => $"{label}（{code}）";

    private static readonly string NoData = CatalogName(ComparisonStatus.SubjectMissing);

    private static readonly string Directions =
        $"{string.Join("、", Enum.GetValues<Direction>().SkipLast(1).Select(CatalogName))}或{CatalogName(Enum.GetValues<Direction>()[^1])}";

    // pipeline-api-and-batch.md#result-labels
    private static readonly string ResultMeaning = $"{ResultLabels.Match}、{ResultLabels.NoMatch}或{ResultLabels.Review}：系統的結果，由人員確認，不是處置；"
        + $"身分不符或沒有候選名單（NO_HIT）與名單條件不成立（NOT_APPLICABLE）都是「{ResultLabels.NoMatch}」，由結果代碼區分；"
        + $"傾向不符合的待審核（{AssessmentPolicy.ReviewLeansNoMatch}）是「{ResultLabels.ReviewLeaningNoMatch}」、"
        + $"傾向符合的待審核（{AssessmentPolicy.ReviewLeansMatch}）是「{ResultLabels.ReviewLeaningMatch}」，結果代碼仍為 REVIEW";

    private static class Headers
    {
        public const string Value = "值";
        public const string Item = "項目";
        public const string Before = "變更前";
        public const string After = "變更後";
        public const string IdentityDecision = "身分判斷";
        public const string PairResultCode = "結果代碼";
        public const string ReviewPriority = "複核優先序";
        public const string Article22 = "第 22 條建議";
        public const string Status = "比對狀態";
        public const string Group = "證據群組";
        public const string Direction = "方向";
        public const string Strength = "強度";
        public const string Identifiers = "識別資訊";
    }

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) AboutTable =
        ("說明", [new("類別", "", ""), new(Headers.Item, "", ""), new(Headers.Value, "", "")]);

    private static class CaseWords
    {
        public const string Group = "案件";
        public const string CaseId = "案件編號";
        public const string SubjectRef = "受檢對象參考碼";
        public const string TriggerEventId = "觸發事件編號";
        public const string Status = "案件狀態";
        public const string Revision = "revision";
        public const string EffectiveRevision = "生效 revision";
        public const string AnalysedAt = "分析時間（UTC）";
        public const string Result = "結果";
        public const string ResultCode = "結果代碼";
        public const string Conclusion = "結論";
        public const string NotEvaluated = "無法評估的名單";
        public const string UnreadRows = "無法讀取的疑似名單列（案件資訊行號）";
        public const string PagesNotRead = "案件網址中未讀入的網頁數";
        public const string JudgmentLookup = "裁判書查詢";
        public const string JudgmentLookupRun = "裁判書查詢編號";
        public const string WebSearch = "網頁搜尋";
        public const string Content = "內容";
        public const string FullContent = "完整：含識別值與比對值，依個人資料規定保管";
        public const string SummaryContent = "摘要：不含識別值與比對值，個人資料只含姓名";
        public const string Changes = "與前一生效 revision 的變更";
        public const string FirstAnalysis = "無前一個生效 revision";

        public static string NotEffective(int? effective) =>
            $"此 revision 不是生效 revision；{(effective is { } e ? $"生效 revision 為 {e}" : "尚無生效 revision")}";

        public static string LookupOfRevision(string lookupId) => $"{lookupId}（此 revision 所載的查詢；之後的查詢若結果相同，不另寫 revision，最近一次見案件摘要的 judgmentLookup）";

        public static string ChangeCount(int count) => $"{count} 項，見「變更」";
    }

    private static class LineageWords
    {
        public const string Group = "沿革";
        public const string SourcePolicyVersion = "名單條件規則版本";
        public const string CodeCatalogVersion = "代碼字典版本";
        public const string SchemaVersion = "儲存格式版本";
        public const string AppVersion = "應用程式版本";
        public const string AsOf = "分析基準日";
        public const string NewsModelVersion = "新聞模型版本";
        public const string ScorePolicyVersion = "評分規則版本（證據分數，提案未核准）";

        public static string InputFile(string name) => $"輸入檔 {name}";

        public static string Profile(ProfileId profileId) => $"名單 {profileId}";

        public static string ProfileSource(string origin, int? listVersion, string? contentHash) =>
            $"{origin}{(listVersion is { } v ? $" 第 {v} 版" : "")}{(contentHash is { } h ? $"，內容雜湊 {h}" : "")}";

        public static string NameStatistics(string source) => $"姓名統計 {source}";

        public static string NameStatisticsSettings(double dependenceFactor, int maxNamesakes) =>
            string.Create(CultureInfo.InvariantCulture, $"倍數 {dependenceFactor}，同名同姓上限 {maxNamesakes}");
    }

    private static class QualityWords
    {
        public const string Group = "品質";
        public const string Hits = "hit 數";
        public const string Cells = "比對格數";
        public const string NotEvaluated = "無法評估的名單數";

        public static string CellsOf(string status) => $"{status}格數";

        public static string RateOf(string status) => $"{status}率";

        public static string Finding(string code) => $"finding {code}";
    }

    private static class DictionaryWords
    {
        public const string TableGroup = "表";
        public const string ColumnGroup = "欄位";

        public static string Column(string table, string header) => $"{table}．{header}";

        public static string ColumnMeaning(string field, string meaning) => $"{field}：{meaning}";
    }

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) HitsTable = ("命中",
    [
        new("命中編號", "hitNumber", "hit 編號，各表以此對應"),
        new("受檢對象", "screenedSubject", "客戶或關聯人（關係）與姓名", Identifying: true),
        new("名單編號", "profileId", "名單編號"),
        new("名單鍵", "profileKey", "名單鍵（DJ:<名單編號>）"),
        new("名單名稱", "profileName", "名單主要姓名"),
        new("命中的姓名", "matchedNames", "疑似名單表中命中的姓名", Identifying: true),
        new("名單類別", "sourceCategories", "名單類別／子類別"),
        new("RCA", "isRca", "疑似名單表標示 Is RCA? = YES"),
        new("附新聞", "attachedNews", "是否附有新聞"),
        new("名單條件", "sourceConditions[status=HIT].type", "狀態為 HIT 的名單條件"),
        new(Headers.IdentityDecision, "identityDecision", "系統身分判斷"),
        new("第三階段列號", "stage3Row", "第三階段決策表列號（1～6）"),
        new("硬衝突", "hardConflict", "第一階段硬衝突代碼"),
        new("身分理由碼", "reasonCodes", "身分判斷的理由碼"),
        new("結果", "pairResult", ResultMeaning),
        new(Headers.PairResultCode, "pairResult", "此組合結果的代碼"),
        new(Headers.ReviewPriority, "reviewPriority", "複核優先序，寫成名稱（代碼）"),
        new("對外理由碼", "pairReasonCodes", "對外結果的理由碼"),
        new(Headers.Article22, "disposition.recommendation", "第 22 條建議，僅供參考"),
        new("第 22 條理由碼", "disposition.reasonCodes", "第 22 條理由碼"),
        new("待查核事項", "disposition.pendingChecks", "尚未執行的查核事項"),
        new("資料品質", "dataQualityFindings", "資料品質 finding"),
        new("無法比對項目", "unknownFields", $"{NoData}或{CatalogName(ComparisonStatus.Uncertain)}的比對項目"),
        new("若條件改變", "wouldChangeIf[].text", "若證件或完整出生日期可比對，身分判斷會移到哪一列；不代表對外結果"),
        new("摘要：內部資料", "summary.internalData", "受檢對象的姓名、出生日期、國籍、性別與證件是否提供", Identifying: true),
        new("摘要：外部資料", "summary.externalData", "名單類別、條件、出生日期、國籍、性別與新聞，[S#] 引用來源表", Identifying: true),
        new("摘要：相符與差異", "summary.agreementsAndDifferences", $"相符、{CatalogName(ComparisonStatus.Conflict)}與無法比對的項目", Identifying: true),
        new("摘要：關鍵佐證或缺口", "summary.keyEvidenceOrGaps", "關鍵佐證或缺口", Identifying: true),
        new("摘要：結論", "summary.conclusion", "身分判斷、對外結果、理由碼與第 22 條建議", Identifying: true),
        new("新聞摘要", "newsDigest.summary", "附加新聞的人物與事件，依固定句型組成，逐句換行；[S#] 引用來源表，細節見新聞人物、新聞事件", Identifying: true),
        new("證據分數：身分合計", "evidenceScore.identity.total", "身分各項證據分數的總和，各項見證據分數表；只說明證據，不判定"),
        new("證據分數：註記", "evidenceScore.identity.applied / conditions[].applied", "規則所做而分數未顯示的事的代碼：作成結論的規則、否決、上限與暫停註記；不是判定"),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) ComparisonTable = ("比對",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("比對項目", "comparison[].field", "固定順序：中文姓名、英文姓名、國籍／所在地國家、年齡（出生日期）、性別、證件號碼／統編、地址、職業／任職機構、其他可識別身分資訊"),
        new("受檢對象的值", "comparison[].subjectValue", $"受檢對象的值；證件與參考號碼已遮罩；沒有值寫「{NoData}」", Identifying: true),
        new("名單的值", "comparison[].profileValue", $"名單的值；證件已遮罩；沒有值寫「{NoData}」", Identifying: true),
        new(Headers.Status, "comparison[].status", "比對狀態，寫成名稱（代碼）"),
        new("差異碼", "comparison[].difference", "差異代碼，多個以「；」連接"),
        new("備註", "comparison[].note", "給複核人員的說明文字", Identifying: true),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) EvidenceTable = ("證據",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new(Headers.Group, "support[] / conflicts[].group", "證據群組"),
        new(Headers.Direction, "direction", $"{Directions}，寫成名稱（代碼）"),
        new(Headers.Status, "status", "比對狀態，寫成名稱（代碼）"),
        new(Headers.Strength, "strength", $"支持強度，寫成名稱（代碼）：{string.Join(" > ", Enum.GetValues<Strength>().Reverse().Select(CatalogName))}"),
        new("細節代碼", "detail", "細節代碼"),
        new("說明", "note", "給複核人員的說明文字", Identifying: true),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) ScoreTable = ("證據分數",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("問題", "evidenceScore.identity / conditions[].type", "IDENTITY（身分）或名單類型（名單條件）"),
        new(Headers.Item, "items[].of", "證據群組、名單類型或法律階段"),
        new(Headers.Direction, "items[].direction", $"{Directions}，寫成名稱（代碼）"),
        new(Headers.Status, "items[].status", $"比對狀態，寫成名稱（代碼）；{NoData}也列出"),
        new(Headers.Strength, "items[].level", "支持強度，寫成名稱（代碼）"),
        new("代碼", "items[].code", "此項的代碼；不給分的項目為空白"),
        new("來源種類", "items[].source", "值的來源種類"),
        new("可信度", "items[].reliability", "來源可信度（提案表）"),
        new("分數", "items[].points", "分數，已乘來源可信度；只說明證據，不判定"),
        new("依據文件", "items[].sources", "此項所依據的文件，對應來源表的來源編號"),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) SourcesTable = ("來源",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("引用編號", "sources[].ref", "摘要中以 [S#] 引用"),
        new("來源編號", "sources[].id", "來源編號"),
        new("名稱", "sources[].name", "來源名稱或新聞出處與標題", Identifying: true),
        new("網址", "sources[].url", "來源網址", Identifying: true),
        new("發布日期", "sources[].publishedOn", "發布日期"),
        new("取得日期", "sources[].retrievedOn", "取得日期"),
        new("用途", "sources[].usedFor", "PROFILE_RECORD、LEGAL_STAGE 或 CONTEXT"),
        new("附於名單", "sources[].attachedToProfile", "是否附於名單"),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) NewsPeopleTable = ("新聞人物",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("姓名", "newsDigest.people[].name", "報導中的姓名或匿稱", Identifying: true),
        new("與名單人物", "newsDigest.people[].match", "PROFILE_NAME、PROFILE_SURNAME 或 OTHER_PERSON"),
        new("身分或職稱", "newsDigest.people[].roles", "報導中緊接在姓名前的身分或職稱"),
        new("角色", "newsDigest.people[].party", "SUSPECT、VICTIM、WITNESS 或 OFFICIAL；空白為看不出"),
        new("出現次數", "newsDigest.people[].mentions", "出現次數"),
        new(Headers.Identifiers, "newsDigest.people[].identifiers", "報導緊接姓名寫出的性別、年齡、出生日期、身分證字號（已遮罩）、國籍、住居地、職業與任職機構", Identifying: true),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) NewsEventsTable = ("新聞事件",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("事件", "newsDigest.events[].type", "事件類型"),
        new("確定程度", "newsDigest.events[].certainty", "STATED、NEGATED、HEDGED 或 REQUESTED"),
        new("說法來源", "newsDigest.events[].source", "MEDIA、INVESTIGATORS、COURT、DEFENCE 或 UNNAMED_SOURCE"),
        new("當事人", "newsDigest.events[].actor", "事件當事人；空白為報導未指明", Identifying: true),
        new("與名單人物", "newsDigest.events[].actorMatch", "當事人與名單人物的關係"),
        new("日期", "newsDigest.events[].date", "日期原文"),
        new("換算日期", "newsDigest.events[].dateValue", "以發布日期換算的日期"),
        new("機關", "newsDigest.events[].agency", "地檢署、法院、調查局、金管會等"),
        new("罪名", "newsDigest.events[].offences", "同句提到的罪名或違法類型"),
        new("風險類別", "newsDigest.events[].offenceCategories", "罪名對應的 RISK_CATEGORY"),
        new("金額", "newsDigest.events[].amount", "金額原文"),
        new("刑度", "newsDigest.events[].penalty", "刑度原文"),
        new("求刑", "newsDigest.events[].requestedPenalty", "檢方求刑原文"),
        new("判決確定", "newsDigest.events[].final", "報導寫明判決確定或定讞"),
        new("原文", "newsDigest.events[].quote", "事件所在句子的原文", Identifying: true),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) ModelEntitiesTable = ("模型人物",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("名稱", "newsDigest.model.entities[].name", "新聞模型找到的姓名或機構名", Identifying: true),
        new("其他寫法", "newsDigest.model.entities[].otherForms", "同一對象在報導中的其他寫法", Identifying: true),
        new("機構", "newsDigest.model.entities[].organisation", "是：機構；否：個人"),
        new("角色", "newsDigest.model.entities[].party", "SUSPECT、VICTIM 或 OFFICIAL；空白為其他或看不出"),
        new("名單人物", "newsDigest.model.entities[].profileName", "姓名與名單人物相同"),
        new("出現次數", "newsDigest.model.entities[].mentions", "出現次數"),
        new("模型版本", "newsDigest.model.version", "人物模型與事件模型的檔案雜湊"),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) ModelEventsTable = ("模型事件",
    [
        new("命中編號", "hitNumber", "hit 編號"),
        new("名稱", "newsDigest.model.entities[].name", "事件當事人，對應模型人物", Identifying: true),
        new("事件", "newsDigest.model.entities[].events[].type", "事件類型"),
        new("確定程度", "newsDigest.model.entities[].events[].certainty", "STATED、NEGATED 或 REQUESTED"),
        new("機率", "newsDigest.model.entities[].events[].probability", "模型機率，至少 0.4"),
        new("原文", "newsDigest.model.entities[].events[].quote", "機率最高的句子原文", Identifying: true),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) ChangesTable = ("變更",
    [
        new("變更種類", "changesFromPreviousRevision[].kind", "與前一個生效 revision 相比：ADDED、REMOVED、RESULT_CHANGED、IDENTITY_CHANGED 或 REASONS_CHANGED"),
        new("名單編號", "profileId", "名單編號"),
        new("名單鍵", "profileKey", "名單鍵"),
        new(Headers.Before, "from", "變更前；結果寫成結果標示（代碼）"),
        new(Headers.After, "to", "變更後；結果寫成結果標示（代碼）"),
    ]);

    private static readonly (string Name, IReadOnlyList<ReportColumn> Columns) CodesTable = ("代碼",
    [
        new("代碼", "code", "代碼（/api/v1/codes/{code}）"),
        new("類別", "kind", "代碼類別"),
        new("中文名稱", "name", "中文名稱"),
        new("說明", "description", "一行說明"),
    ]);
}
