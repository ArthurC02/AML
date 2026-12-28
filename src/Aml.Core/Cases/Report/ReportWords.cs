using System.Globalization;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.SharedKernel;

namespace Aml.Core.Cases.Report;

internal static class ReportWords
{
    public const string HeaderItem = "項目";
    public const string HeaderResultCode = "結果代碼";
    public const string HeaderStatus = "比對狀態";
    public const string HeaderDirection = "方向";
    public const string HeaderStrength = "強度";

    public const string CaseGroup = "案件";
    public const string CaseNumber = "案件編號";
    public const string SubjectReference = "受檢對象參考碼";
    public const string TriggerEvent = "觸發事件編號";
    public const string CaseState = "案件狀態";
    public const string ThisRevision = "revision";
    public const string EffectiveRevision = "生效 revision";
    public const string AnalysedAt = "分析時間（UTC）";
    public const string Result = "結果";
    public const string Conclusion = "結論";
    public const string NotEvaluated = "無法評估的名單";
    public const string UnreadRows = "無法讀取的疑似名單列（案件資訊行號）";
    public const string DocumentsNotRead = "案件網址中未讀入的網頁數";
    public const string LookupSaid = "裁判書查詢";
    public const string LookupNumber = "裁判書查詢編號";
    public const string SearchSaid = "網頁搜尋";
    public const string Content = "內容";
    public const string FullContent = "完整：含識別值與比對值，依個人資料規定保管";
    public const string SummaryContent = "摘要：不含識別值與比對值，個人資料只含姓名";
    public const string ChangesMade = "與前一生效 revision 的變更";
    public const string FirstAnalysis = "無前一個生效 revision";

    public const string LineageGroup = "沿革";
    public const string InputFileRead = "輸入檔";
    public const string ListProfile = "名單";
    public const string NameStatistics = "姓名統計";
    public const string SourcePolicyVersion = "名單條件規則版本";
    public const string CodeCatalogVersion = "代碼字典版本";
    public const string SchemaVersion = "儲存格式版本";
    public const string AppVersion = "應用程式版本";
    public const string AsOf = "分析基準日";
    public const string NewsModelVersion = "新聞模型版本";
    public const string ScorePolicyVersion = "評分規則版本（證據分數，提案未核准）";

    public const string QualityGroup = "品質";
    public const string AlertCount = "警示數";
    public const string CellCount = "比對格數";
    public const string NotEvaluatedCount = "無法評估的名單數";

    public const string TableGroup = "表";
    public const string ColumnGroup = "欄位";

    public static readonly string NoData = CodeCatalog.Name(ComparisonStatus.SubjectMissing);

    public static readonly string Directions =
        $"{string.Join("、", Enum.GetValues<Direction>().SkipLast(1).Select(CodeCatalog.Name))}或{CodeCatalog.Name(Enum.GetValues<Direction>()[^1])}";

    public static readonly string ResultMeaning = $"{ResultLabels.Match}、{ResultLabels.NoMatch}或{ResultLabels.Review}：系統的結果，由人員確認，不是處置；"
        + $"身分不符或沒有候選名單（NO_HIT）與名單條件不成立（NOT_APPLICABLE）都是「{ResultLabels.NoMatch}」，由結果代碼區分；"
        + $"傾向不符合的待審核（{AssessmentPolicy.ReviewLeansNoMatch}）是「{ResultLabels.ReviewLeaningNoMatch}」、"
        + $"傾向符合的待審核（{AssessmentPolicy.ReviewLeansMatch}）是「{ResultLabels.ReviewLeaningMatch}」，結果代碼仍為 REVIEW";

    public static string YesNo(bool value) => value ? "是" : "否";

    public static string? Joined(IEnumerable<string> values) => SummarySentences.NullIfEmpty(SummarySentences.JoinParts(values));

    public static string NotEffective(int? effective) =>
        $"此 revision 不是生效 revision；{(effective is { } e ? $"生效 revision 為 {e}" : "尚無生效 revision")}";

    public static string ChangeCount(int count) => $"{count} 項，見「變更」";

    public static string ColumnOf(string table, string header) => $"{table}．{header}";

    public static string FieldMeaning(string field, string meaning) => $"{field}：{meaning}";

    public static string FindingCounted(string finding) => $"finding {finding}";

    public static string WithCode(string words, string code) => $"{words}（{code}）";

    public static string CellsOf(string status) => $"{status}格數";

    public static string RateOf(string status) => $"{status}率";

    public const string LookupOfRevision = "（此 revision 所載的查詢；之後的查詢若結果相同，不另寫 revision，最近一次見案件摘要的 judgmentLookup）";

    public static string ProfileSource(ProfileUse used) =>
        $"{used.Origin}{(used.ListVersion is { } v ? $" 第 {v} 版" : "")}{(used.ContentHash is { } hash ? $"，內容雜湊 {hash}" : "")}";

    public static string NameStatisticsSettings(NameFrequencyUse used) =>
        string.Create(CultureInfo.InvariantCulture, $"倍數 {used.DependenceFactor}，同名同姓上限 {used.MaxNamesakes}");
}
