using System.Globalization;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static readonly TableLayout AboutTable = new("說明", [new("類別", "", ""), new(Headers.Item, "", ""), new(Headers.Value, "", "")]);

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
        public const string DocumentsNotRead = "案件網址中未讀入的網頁數";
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
}
