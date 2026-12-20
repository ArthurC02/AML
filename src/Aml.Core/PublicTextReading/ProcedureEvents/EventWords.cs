namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal static class EventWords
{
    private static readonly (int Days, string[] Words)[] RelativeDays = [(1, ["昨天", "昨日"]), (0, ["今天", "今日"]), (2, ["前天", "前日"])];

    public static readonly Dictionary<string, int> DaysBack =
        RelativeDays.SelectMany(d => d.Words.Select(w => (Word: w, d.Days))).ToDictionary(x => x.Word, x => x.Days, StringComparer.Ordinal);

    public const string LastYear = "去年";
    public const string ThisYear = "今年";
    public const string LastMonth = "上月";
    public const string ThisMonth = "本月";
    public const string LastYearMark = "去";

    public const char DocumentMark = '書';

    public const string SummaryJudgmentRequest = "聲請簡易";
    public const string DetentionRequest = "聲押";
    public const string Request = "聲請";
    public const string Whether = "是否";
    public const string NotNecessarily = "未必";
    public const string NotRuledOut = "不排除";
}
