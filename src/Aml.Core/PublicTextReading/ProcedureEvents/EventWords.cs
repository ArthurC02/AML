using System.Buffers;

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
    public const string RequestWords = $"{Request}|{DetentionRequest}|提請|報請|呈請";
    public const string Whether = "是否";
    public const string NotNecessarily = "未必";
    public const string NotRuledOut = "不排除";
    public const string DoubtWords = "不|未|無|非|否|沒|免|拒|請|擬|將|若|可能";

    public static readonly string[] Contrasts = ["但", "然而", "不過", "卻", "惟", "只是"];
    public static readonly SearchValues<string> ContrastClauses = SearchValues.Create([.. Contrasts.Select(c => "，" + c)], StringComparison.Ordinal);
    public static readonly string[] Conditions = ["若", "如果", "倘若", "假如", "一旦"];
    public static readonly string[] Denials = ["不", "不予", "不得", "免予", "無須", "不准"];

    public static readonly SearchValues<string> Granted = SearchValues.Create(["獲准", "裁准", "准予", "裁定羈押"], StringComparison.Ordinal);
    public static readonly SearchValues<string> Outcomes = SearchValues.Create(["遭", "獲准", "駁回", "不予"], StringComparison.Ordinal);
    public const string RefusalWords = "駁回|未獲准|不准|無保請回";
    public static readonly SearchValues<string> Refusals = SearchValues.Create(RefusalWords.Split('|'), StringComparison.Ordinal);
    public const string CourtWords = "法院|法官|合議庭|[臺台]灣高等法院|高等法院|最高法院|高院|\\p{IsCJKUnifiedIdeographs}{2}(?:地方法院|地院)";
    public const string PlaceWords = @"(?:[臺台]灣|最高|\p{IsCJKUnifiedIdeographs}{2,3}[省市縣區]|[臺台][北中南東]|新北|士林|桃園|新竹|苗栗|南投|彰化|雲林|嘉義|高雄|橋頭|屏東|花蓮|宜蘭|基隆|澎湖|金門|連江)";
    public const string ProsecutorsApprove = $"{PlaceWords}{{0,2}}(?:人民)?檢察(?:院|機關)(?:依法)?(?:批准|核准)";
    public const string SameDayWords = "[當翌隔次同][日天晚夜]";
    public const string DeliveredWords = $"(?:解送|押送|送往|送交|送)(?:至|到|進|入|往)?{PlaceWords}{{0,2}}看守所(?:執行)?";
    public const string OtherCaseWords = "(?:另案|他案|(?<!特)別案|另件|另宗|(?<![目日])前案(?![發情經由])|另[外有]?一[案起件宗])";
    public const string HopeWords = "盼|盼望|希望|請求";
    public static readonly SearchValues<string> BailMoney = SearchValues.Create(["繳納", "保證金", "保金", "籌"], StringComparison.Ordinal);

    public static readonly (string Cue, NewsSource Source)[] Attributions =
    [
        .. new[] { "檢方指控", "檢方認定", "檢方指出", "檢方調查", "檢方查出", "起訴書指出", "起訴書", "檢調", "檢警", "警方調查", "警方指出", "警方查出",
            "調查局指出", "檢察官認定", "檢察官指出", "據檢方", "據警方" }.Select(c => (c, NewsSource.Investigators)),
        .. new[] { "判決指出", "判決書", "判決認定", "法院認定", "法院指出", "法院審理", "合議庭", "法官認為" }.Select(c => (c, NewsSource.Court)),
        .. new[] { "否認", "堅稱", "辯稱", "喊冤", "律師表示", "律師指出" }.Select(c => (c, NewsSource.Defence)),
        .. new[] { "據了解", "據悉", "據報", "據傳", "傳出", "消息指出", "知情人士" }.Select(c => (c, NewsSource.UnnamedSource)),
    ];
}
