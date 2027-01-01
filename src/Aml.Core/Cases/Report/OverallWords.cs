using System.Globalization;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.Cases.Report;

internal static class OverallWords
{
    public const string Title = "F｜全案總結 P37–P42";

    public static readonly IReadOnlyList<string> Questions = ["整案判定", "內部資料說明", "外部資料說明", "內外部資料一致及差異", "關鍵依據或資料不足／矛盾", "最後結論"];

    private const string PageName = "疑似名單 ";

    public static string NotEffective(int revision, int? effective) =>
        InBrackets($"revision {Number(revision)}，不是生效 revision；{(effective is { } known ? $"生效 revision 為 {Number(known)}" : "尚無生效 revision")}");

    public const string StillRunning = "（案件仍在處理中，結果尚非最終）";
    public const string LastAnalysisFailed = "（最近一次重新分析失敗，本報告是先前的結果）";

    public const string NothingExternal = "未使用外部資料：沒有附加新聞，也沒有讀取網頁、查詢裁判書或搜尋網頁";
    public const string NoNews = "沒有附加新聞，已讀入的網頁中也沒有疑似名單的新聞";

    public static string ScreenedDocuments(int count) => $"已比對 {Number(count)} 份網頁或裁判書所載的人物或公司";

    public static string AllRead(int count) => $"案件網址 {Number(count)} 頁都已讀入";

    public const string SearchRead = "已搜尋網頁，保留的網頁都已讀取";

    public static string NoCandidates(string? notRead) => notRead is null ? "沒有疑似名單" : $"已讀入的資料中沒有疑似名單{InBrackets(notRead)}";

    public static string NothingCompared(string noCandidates) => $"{noCandidates}，沒有進行客戶與名單的比對。";

    public const string IncompleteMark = "（分析不完整）";

    public static string Pages(IEnumerable<int> pages) => PageName + Join(pages.Select(Number));

    public static string PageWith(int page, string what) => $"{PageName}{Number(page)}{InBrackets(what)}";

    public static string PageSays(string pages, string said) => $"{pages}：{said}";

    public static string NewsCount(int count) => $"{Number(count)} 則";

    public static string NewsOf(string pages) => $"附加新聞與依網址讀取的新聞：{pages}";

    public static string TakenFrom(string pages, string document) => $"{pages} 取自{document}";

    public static string ToldByMoreThanOne(IEnumerable<SharedEvent> events) => $"不同來源所載視為同一事件：{string.Join("；", events.Select(Told))}。";

    private static string Told(SharedEvent shared) =>
        $"{shared.Actor} {(shared.Date is { } date ? $"{date} " : "")}{(shared.Certainty == NewsCertainty.Requested ? CodeCatalog.Table.Name(shared.Certainty) : "")}{CodeCatalog.Table.Name(shared.Type)}{NewsSummaryWords.ExecutionToCheck(shared.Type, shared.Certainty)}"
        + $"{InBrackets(shared.Reprinted ? "原句相同，應為轉載" : "當事人、日期與同句罪名類別相同")}"
        + $"{(shared.Offences.Count == 0 ? "" : $"，同句罪名：{Join(shared.Offences.Select(offence => CodeCatalog.Table.Find(offence)?.Name ?? offence))}")}，見於{Join(shared.Reports.Select(report => $"{PageName}{Number(report.AlertNumber)}[{report.SourceRef}]"))}";

    public static string NoListRecord(string pages) => $"{pages} 不是名單記錄，沒有本行名單資料";

    public static string Counted(int all, IEnumerable<string> byLabel) => $"疑似名單共 {Number(all)} 筆，{Join(byLabel)}";

    public static string LabelCount(string label, int count) => $"{label} {Number(count)} 筆";

    public static string NotEvaluated(IEnumerable<string> keys) => $"名單 {Join(keys)} 無法評估";

    public static string UnreadRows(IEnumerable<int> lines) => $"案件資訊第 {Join(lines.Select(Number))} 行的疑似名單無法讀取";

    public static string ListRecords(IEnumerable<string> pages) => $"名單記錄：{Join(pages)}";

    public static string WithSupport(IEnumerable<string> pages) => $"有支持是同一人的佐證：{Join(pages)}";

    public static string WithConflict(IEnumerable<string> pages) => $"有指向不是同一人的證據：{Join(pages)}";

    public static string WithNeither(string pages) => $"沒有佐證也沒有不一致的證據：{pages}";

    public static string CaseConcluded(string label) => $"整案結果為「{label}」。";

    public static string HumansDecide(string pages) => $"{pages} 符合，由人員決定處置。";

    public static string ConfirmConditions(string pages) => $"{pages} 已判斷是同一對象，由人員確認名單條件是否成立。";

    public static string JudgeIdentity(string pages) => $"{pages} 由人員判斷是否為同一對象。";

    public static string AnalyseAgain(string gaps) => $"分析不完整（{gaps}），補齊資料後須重新分析。";

    public static string ReadByHand(string notRead) => $"{notRead}，由人員自行查看。";

    public const string LookUpByHand = "裁判書查詢不完整，由人員另行查核。";
    public const string SearchByHand = "網頁搜尋不完整，由人員另行查核。";
    public const string NothingLeft = "沒有須由人員覆核的疑似名單，處置仍由人員確認。";

    public static string NotChecked(SourceNotChecked gap) => $"{Unfinished(gap)}，不得視為查無資料。";

    public static string CheckByHand(SourceNotChecked gap) => $"{Unfinished(gap)}，由人員另行查核。";

    private static string Unfinished(SourceNotChecked gap) =>
        $"{CodeCatalog.Table.Name(gap.Source)}未查完{InBrackets(CodeCatalog.Table.Entries(gap.Reason) is [var reason, ..] ? reason.Name : gap.Reason)}";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
