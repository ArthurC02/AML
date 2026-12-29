using System.ComponentModel;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Explanation;

public sealed record ComparisonRow(
    [property: Description($"比對項目（固定順序：{ComparisonWords.FieldsInOrder}）")] string Field,
    [property: Description("受檢對象的值；證件與參考號碼已遮罩")][property: Sensitivity(Sensitivity.Identifier)] string? SubjectValue,
    [property: Description("名單的值；證件已遮罩")][property: Sensitivity(Sensitivity.Identifier)] string? ProfileValue,
    [property: Description("比對狀態，見 /api/v1/codes")] ComparisonStatus Status,
    [property: Description("差異代碼，多個以「；」連接，見 /api/v1/codes")] string? Difference,
    [property: Description("給複核人員的說明文字，例如報導年齡的推算")][property: Sensitivity(Sensitivity.Personal)] string? Note = null);

public sealed record PartyRelationship(
    [property: Description("SUBJECT：銀行資料記載；PROFILE：名單記載")] string Side,
    [property: Description("關係人姓名或公司名稱")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("關係，依來源原文")] string Relation,
    [property: Description("是否為公司或組織")] bool IsEntity,
    [property: Description("名單記載的關係人名單編號")] ProfileId? ProfileId = null);

public sealed record ExplanationSummary(
    [property: Description("受檢對象資料（銀行內部）：姓名、出生日期、國籍、性別與證件是否提供")][property: Sensitivity(Sensitivity.Personal)] string ScreenedSubjectData,
    [property: Description("名單資料：名單類別、條件、出生日期、國籍、性別與新聞，[S#] 引用來源")][property: Sensitivity(Sensitivity.Personal)] string ProfileData,
    [property: Description("相符、不一致與無法比對的項目")] string AgreementsAndDifferences,
    [property: Description("關鍵佐證或缺口")] string KeyEvidenceOrGaps,
    [property: Description("結論：身分判斷、對外結果、理由碼與第 22 條建議")] string Conclusion);

public sealed record AlertExplanation(
    [property: Description("警示編號，從 1 開始")] int AlertNumber,
    [property: Description("受檢對象：客戶或關聯人（關係）與姓名")][property: Sensitivity(Sensitivity.Personal)] string SubjectLabel,
    [property: Description("名單鍵（DJ:<名單編號>；/api/v1/profiles 路由使用）")] ProfileKey ProfileKey,
    [property: Description("名單主要姓名")][property: Sensitivity(Sensitivity.Personal)] string? ProfileName,
    [property: Description("疑似名單表中命中的姓名")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> MatchedNames,
    [property: Description("疑似名單表標示 Is RCA? = YES")] bool IsRca,
    [property: Description("名單類別／子類別")] IReadOnlyList<string> SourceCategories,
    [property: Description("名單條件（與身分判斷各自獨立）")] IReadOnlyList<SourceCondition> SourceConditions,
    [property: Description("是否附有新聞")] bool AttachedNews,
    [property: Description("固定順序的比對表")] IReadOnlyList<ComparisonRow> Comparison,
    [property: Description("雙方記載的關係人")] IReadOnlyList<PartyRelationship> Relationships,
    [property: Description("支持同一人的證據")] IReadOnlyList<Evidence> Support,
    [property: Description("不一致的證據")] IReadOnlyList<Evidence> Conflicts,
    [property: Description("無資料或無法判定的比對項目")] IReadOnlyList<string> UnknownFields,
    [property: Description("第一階段硬衝突代碼")] string? HardConflict,
    [property: Description("第三階段決策表列號（1～6）")] int? Stage3Row,
    [property: Description("對比式解釋：若證件或完整出生日期可比對，身分判斷會移到哪一列；不代表對外結果")] IReadOnlyList<WouldChangeIf> WouldChangeIf,
    [property: Description("系統身分判斷")] IdentityDecision IdentityDecision,
    [property: Description("此組合的對外結果")] ScreeningAssessment PairResult,
    [property: Description("複核優先序")] ReviewPriority? ReviewPriority,
    [property: Description("對外結果的理由碼")] IReadOnlyList<string> PairReasonCodes,
    [property: Description("待審核組合的傾向（只在 REVIEW 旁）：TOWARD_NO_MATCH 寫成不符合（待審核）、TOWARD_MATCH 寫成符合（待審核），結果仍為 REVIEW；其餘為 NONE")] Leaning Leaning,
    [property: Description("第 22 條建議，僅供參考")] DispositionRecommendation Disposition,
    [property: Description("身分判斷的理由碼")] IReadOnlyList<string> ReasonCodes,
    [property: Description("資料品質 finding，見 /api/v1/codes")] IReadOnlyList<string> DataQualityFindings,
    [property: Description("來源；Ref 在摘要中以 [S#] 引用")] IReadOnlyList<ExplanationSource> Sources,
    [property: Description("五段式摘要")] ExplanationSummary Summary,
    [property: Description("每則附加新聞的人物、事件與固定句型摘要，依附加新聞順序，依規則讀出；不影響任何判斷。沒有附加新聞時為空")] IReadOnlyList<NewsDigest> NewsDigests)
{
    [property: Description("證據分數：此組合全部證據的完整說明，每個證據群組與名單條件一列與其分數（評分規則提案版，未核准）；分數不判定，身分與名單條件由規則判定")]
    public required EvidenceScore EvidenceScore { get; init; }

    [property: Description("受檢對象是關聯人；否則是客戶")]
    public required bool ScreensRelatedParty { get; init; }

    [property: Description("只由新聞模型讀出的文件人物（MODEL_READ）：分析當時，讀出此人的模型版本是否為目前版本，見 lineage.documents 的 newsModelStanding；其他對象省略")]
    public ModelStanding? NewsModelStanding { get; init; }

    private const int MaxDecisiveEvidence = 3;

    public UnreadNews? NewsNotRead() => NewsDigests.Select(digest => digest.NotRead).FirstOrDefault(unread => unread is not null);

    public IReadOnlyList<ListType> ConditionsHit() => [.. SourceConditions.Where(condition => condition.Status == ConditionStatus.Hit).Select(condition => condition.Type)];

    public IReadOnlyList<Evidence> DecisiveEvidence()
    {
        if (IdentityDecision == IdentityDecision.Match) return [.. MatchEvidence()];
        return [.. Stage3Rows.IsDecidedBySupport(Stage3Row) ? StrongestSupport() : ConflictsInReasonCodeOrder()];
    }

    private IEnumerable<Evidence> MatchEvidence() => IdentityBases.Of(IdentityDecision, HardConflict, ReasonCodes) switch
    {
        IdentityBasis.MatchByWeight => StrongestSupport(),
        IdentityBasis.DirectNameBirth => SupportIn(EvidenceGroup.DateOfBirth),
        IdentityBasis.DirectDocument => SupportIn(EvidenceGroup.IdentityDocument),
        IdentityBasis.DirectDocumentBirth => SupportIn(EvidenceGroup.IdentityDocument, EvidenceGroup.DateOfBirth),
        IdentityBasis.DirectEntityIdentifier => SupportIn(EvidenceGroup.EntityIdentifier),
        _ => [],
    };

    private IEnumerable<Evidence> SupportIn(params EvidenceGroup[] groups) => groups.SelectMany(group => Support.Where(e => e.Group == group));

    private IEnumerable<Evidence> StrongestSupport() => Support.OrderByDescending(e => e.Strength).Take(MaxDecisiveEvidence);

    private IEnumerable<Evidence> ConflictsInReasonCodeOrder()
    {
        var codes = ReasonCodes.ToList();
        return Conflicts.Select(e => (Evidence: e, Rank: e.Detail is { } d ? codes.IndexOf(CodeTable.Key(d)) : -1))
            .Where(x => x.Rank >= 0).OrderBy(x => x.Rank).Take(MaxDecisiveEvidence).Select(x => x.Evidence);
    }
}

public sealed record ExplanationSource(
    [property: Description("摘要中的引用編號（S1、S2…）")] string Ref,
    [property: Description("來源編號")] string Id,
    [property: Description("來源名稱或新聞出處與標題")] string Name,
    [property: Description("來源網址")] string? Url,
    [property: Description("發布日期")] string? PublishedOn,
    [property: Description("取得日期")] string? RetrievedOn,
    [property: Description("用途：PROFILE_RECORD、LEGAL_STAGE、CONTEXT")] string UsedFor,
    [property: Description("是否附於名單")] bool AttachedToProfile,
    [property: Description("新聞的媒體或發布單位；未載明或不是新聞時省略")] string? Publisher = null);

public sealed record CaseExplanation(
    [property: Description("每組受檢對象與名單的解釋")] IReadOnlyList<AlertExplanation> Alerts,
    [property: Description("與前一個生效 revision 的差異；之前沒有生效的 revision 時為 null")] IReadOnlyList<PairChange>? ChangesFromPreviousRevision,
    [property: Description("案件網址（pageUrls 與負面新聞名單的來源網址）中未讀入的網頁數，仍在讀取的也計入；不影響結案，沒有時省略；各頁見 result.requestedDocuments")] int? RequestedDocumentsNotRead = null,
    [property: Description("裁判書查詢的說明：是否完整、缺漏原因、收集範圍與未比對的人數；案件未查詢裁判書時省略，結構化內容見 result.judgmentLookup")] string? JudgmentLookup = null,
    [property: Description("網頁搜尋的說明：最近一次搜尋有未得到回答的查詢與其原因，或保留的網頁有未讀取的頁數，不得視為查無相關網頁；都已回答並讀取或沒有搜尋時省略，結構化內容見 result.latestSearch")] string? WebSearch = null,
    [property: Description("兩個以上來源報導的同一事件（同一當事人、事件類型、日期與罪名類別）：只算一件並列出全部來源，由此看出哪些警示提到同一事件；各警示仍各自判定，沒有時省略")] IReadOnlyList<SharedEvent>? SharedEvents = null)
{
    [property: Description("儲存格式版本")]
    public int SchemaVersion { get; init; } = StoredFormat.Version;

    public UnreadNews? NewsNotRead() => Alerts.Select(alert => alert.NewsNotRead()).FirstOrDefault(unread => unread is not null);
}

public static class SourceUse
{
    public const string ProfileRecord = "PROFILE_RECORD";
    public const string LegalStage = "LEGAL_STAGE";
    public const string Context = "CONTEXT";
}

public static class PartyRelationshipSide
{
    public const string Subject = "SUBJECT";
    public const string Profile = "PROFILE";
}
