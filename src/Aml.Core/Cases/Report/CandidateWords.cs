using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.Identifications;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.SharedKernel.Phrasing;
using ConditionStatus = Aml.Core.Cases.Conditions.ConditionStatus;

namespace Aml.Core.Cases.Report;

internal static class CandidateWords
{
    public const string ListedTitle = "A｜疑似名單基本資訊 P01–P09";
    public const string ComparedTitle = "D｜欄位比對 P23–P31";
    public const string JudgedTitle = "E｜名單判斷 P32–P36";

    public static readonly IReadOnlyDictionary<string, string> WorkbookItems = new Dictionary<string, string>
    {
        [ComparisonWords.ChineseName] = "中文姓名",
        [ComparisonWords.EnglishName] = "英文姓名（含拼音／順序）",
        [ComparisonWords.Country] = "國籍／所在地國家",
        [ComparisonWords.Age] = "年齡",
        [ComparisonWords.Gender] = "性別",
        [ComparisonWords.Identifier] = "證件號碼／統編",
        [ComparisonWords.Address] = "地址",
        [ComparisonWords.Occupation] = "職業或任職機構",
        [ComparisonWords.Other] = "其他可識別身分資訊",
    };

    public static readonly IReadOnlyList<string> Questions = ["逐筆判定", "使用哪些內部資料", "使用哪些外部資料", "如何評估一致及差異資訊", "如何形成最終建議"];

    public const string Related = "關聯人";
    public const string NotListed = "名單未記載";
    public const string NotOfAnEntity = "不適用：名單對象不是自然人";

    public const string Same = "一致";
    public const string PartlySame = "部分一致";
    public const string NotIdentical = "不相同";
    public const string Different = "不一致";
    public const string Undecided = "無法判定";
    public const string NotCompared = "無法比對";
    public const string NotApplicable = "不適用";

    public static readonly string[] OutcomesInOrder = [Same, PartlySame, NotIdentical, Different, Undecided, NotCompared, NotApplicable];

    private static readonly Dictionary<string, string> PlainReasons = new()
    {
        [EvidenceDetails.NotComparable] = "證件類型或發證國不同",
        [EvidenceDetails.NotComparableCrossScript] = "雙方姓名使用不同文字",
        [Findings.VariantCharacters] = "簡繁或異體字",
        [ReasonCodes.SourceQualityDowngrade] = "資料互相矛盾或有疑慮，不自動認定",
        [EvidenceDetails.SoftDifference] = "地址不完全相同，僅供參考",
        [EvidenceDetails.SameAddressNoPeriod] = "地址相同，但沒有居住期間可核對",
        [EvidenceDetails.DifferentOrganization] = "任職機構不同，僅供參考",
        [ReasonCodes.NoNonPrerequisiteSupport] = "沒有姓名、國籍、性別以外的佐證",
        [ReasonCodes.EvidenceAgainstWithoutSupport] = "有不利事實而沒有任何佐證",
        [ReasonCodes.StrongSupportCombination] = "完整出生日期相符，另有其他佐證",
        [ReasonCodes.ConsistentAtAvailablePrecision] = "在現有資料的精度內一致",
        [ReasonCodes.ImpossibleAgeAtReportedEvent] = "名單所載事件發生時，客戶的年齡不可能",
        [SourceConditions.DocumentFirmStageNotRead] = "未讀出此公司在案件中的法律階段",
    };

    private static readonly (string Code, string Name)[] IdentificationTypes =
    [
        (IdentificationType.NationalId, "身分證字號"), (IdentificationType.ResidentCertificate, "居留證"), (IdentificationType.Passport, "護照"),
        (IdentificationType.RegistrationNumber, "登記號碼"), (IdentificationType.ImoNumber, "船舶 IMO 號碼"),
    ];

    public static string? Reason(string code) => PlainReasons.GetValueOrDefault(CodeTable.Key(code)) ?? CodeCatalog.Table.Entries(code).Select(entry => entry.Name).FirstOrDefault();

    public static string Because(IEnumerable<string> codes) => Join(codes.Select(Reason).OfType<string>().Distinct()) is { Length: > 0 } reasons ? InBrackets(reasons) : "";

    public static string WithIdentificationNames(string value) => IdentificationTypes.Aggregate(value, (text, type) => text.Replace(type.Code, type.Name, StringComparison.Ordinal));

    public static string OnlyInNotes(string note) => $"名單欄位未記載；{note}";

    public static string AlsoStated(IEnumerable<string> stated) => $"{NotListed}；來源文件所載：{Join(stated)}";

    public static string SameAsCustomer(string side, string because) => $"與本行{side}資料一致{because}";

    public static string Values(string side, string? own, string? listed) => $"{side} {own ?? NotProvided}；名單 {listed ?? "未記載"}";

    public static string NeitherHas(string side, string item) => $"本行{side}資料與名單都未記載{item}";

    public static string CustomerLacks(string side, string item) => $"本行{side}資料未記載{item}";

    public static string ListLacks(string item) => NotListed + item;

    public const string ListUnread = "名單有記載但無法判讀，視同未記載；請看名單原文";

    public static string Unread(string whose, string item) => $"{whose}所載{item}無法判讀，視同未記載";

    public const string NotOfOneKind = "雙方所載內容不同類或不完整，不能對照";

    public static string Identity(IdentityDecision decision, bool entity) => decision switch
    {
        IdentityDecision.Match => "是同一",
        IdentityDecision.ProbableMatch => "很可能是同一",
        IdentityDecision.NoMatch => "不是同一",
        _ => "無法確定是否為同一",
    } + (entity ? "實體" : "人");

    public static string Condition(string type, ConditionStatus status, string because) => type + status switch
    {
        ConditionStatus.Hit => "成立",
        ConditionStatus.NotHit => "不成立",
        _ => "無法確定",
    } + because;

    public static string OfConditions(IEnumerable<string> conditions) => $"名單條件：{Join(conditions)}";

    public static string WhoeverItIs(string conditions) => $"不論是否為同一人，名單條件都不成立；{conditions}";

    public static string Judged(string label, string grounds) => $"{label}：{grounds}。";

    public static string CustomerData(string side, IEnumerable<string> fields) => $"本行{side}資料：{OrMissing(Join(fields))}";

    public static string ListData(string key, string categories, string fields) => $"名單記錄 {key}{(categories.Length > 0 ? InBrackets(categories) : "")}：{OrMissing(fields)}";

    public static string Died(IReadOnlyList<PartialDate> on) => on.Count > 0 ? $"名單記載此人已於 {string.Join(" 或 ", on)} 死亡，請核對客戶是否在世及所附新聞的日期" : "名單記載此人已故（未載死亡日期），請核對客戶是否在世";

    public static string NotActive(string status) => $"名單記錄的狀態為「{status}」，請向名單供應商確認是否仍有效";

    public const string ProfileNotes = "名單附註";

    public static string NotOfTheList(ProfileKey key) => $"此對象取自{Document(key)}，沒有本行名單記錄";

    public static string Document(ProfileKey key) => key.IsJudgment ? "法院裁判書" : "網頁";

    public static string Read(string what, IReadOnlyList<string> names) => $"{what} {names.Count} 筆（{Join(names)}）";

    public const string AttachedNews = "附加新聞";
    public const string PagesByUrl = "依網址讀取的新聞網頁";

    public static string Outcome(string outcome, IReadOnlyList<string> fields) => $"{outcome} {fields.Count} 項：{Join(fields)}";

    public static string Supporting(string evidence) => $"支持是同一人的佐證：{evidence}";

    public static string Against(string evidence) => $"指向不是同一人的證據：{evidence}";

    public const string NothingSupports = "沒有支持是同一人的佐證（姓名、國籍、性別相符只是前提條件，不算佐證）";

    public static string OfStrength(EvidenceGroup group, Strength strength) => $"{CodeCatalog.Table.Name(group)}（強度{CodeCatalog.Table.Name(strength)}）";

    public static string Weighed(IdentityDecision decision) => decision switch
    {
        IdentityDecision.Match => "佐證足以認定是同一對象",
        IdentityDecision.NoMatch => "不利的證據足以排除同一對象",
        _ => "證據不足以認定或排除同一對象",
    };

    public static string DecidedBy(string evidence, string identity) => $"決定依據：{evidence}，判斷{identity}。";

    public static string LeftOpenBy(string identity, string reasons) => $"{identity}{reasons}。";

    public static string MainEvidence(string evidence) => $"主要證據：{evidence}。";

    public static string MissingOfCustomer(string fields) => $"名單有值而本行資料未提供或無法使用：{fields}。";

    public static string SoConcluded(string conditions, string label) => $"{conditions}，結論為「{label}」。";

    public const string ChangesOnlyIfWrong = "據以判斷的資料經查證有誤時，身分判斷才會改變。";

    public const string ReviewAllEvidence = "現有規則不足以認定或排除，須由人員覆核上述證據。";

    public static string WouldChange(IEnumerable<string> changes) => $"取得下列資料會改變身分判斷：{JoinParts(changes)}。";

    public static string Would(string assumed, string identity) => $"若{assumed}，{identity}";

    public static string Recommended(Recommendation recommendation, string because) => $"第 22 條建議：{CodeCatalog.Table.Name(recommendation)}{because}，僅供參考。";
}
