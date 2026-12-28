using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial record EventSlots(string? Date, PartialDate? DateValue, string? Agency, string? Penalty, string? RequestedPenalty, bool Final)
{
    public const int MaxText = 2000;
    private const int MaxDates = 10;
    private const string CurrencyMarks = "元幣圓金$";
    private const string Currency = @"(?:新[台臺]幣|台幣|NT\$|美金|美元|人民幣|港幣|日圓|歐元)";
    private const string Digits = @"[\d,.一二三四五六七八九十兩百千]+";
    private const string Counted = $"(?:{Digits}[萬億]+){{0,2}}{Digits}[多餘余]?";
    private const string Sum = $"(?:逾|超過|近|約|高達|上看)?(?:{Currency}?{Counted}[萬億]*[多餘余]?(?:{Currency}|元)|{Currency}{Counted}[萬億]+)";
    private const string Term = @"(?:[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?|[\d一二三四五六七八九十兩]+個?月)";
    private const string PlaceName = @"(?:呼和浩特|[\p{IsCJKUnifiedIdeographs}-[由在經被向對將及和與的是於从從日月省市縣區]]{2,3})";
    private const string MainlandPlace = $"(?:(?:內蒙古|廣西壯族|寧夏回族|新疆維吾爾|西藏)自治區|{PlaceName}[省市縣區州])(?:{PlaceName}[市縣區])?";

    public static WrittenText Head(WrittenText text) => text.Part(0, TextCharacters.Head(text.Read, MaxText).Length);

    public static EventSlots Of(WrittenText whole, PartialDate? published, int? latestYear)
    {
        var written = Head(whole);
        var text = written.Read;
        string? Value(Capture? found) => found is null or Group { Success: false } ? null : written.Cut(found);
        var date = DatePattern().Matches(text).Take(MaxDates).FirstOrDefault(m => !IsTerm(text, m));
        var sentenced = RequestedPenaltyPattern().Replace(text, m => TextSpacing.Blank(m.Length));
        var penalties = PenaltyPattern().Matches(sentenced).Take(5).Select(Years).DistinctBy(y => y.Value, StringComparer.Ordinal).Select(Value).ToList();
        return new(Value(date), EventDates.Resolve(date?.Value, published, latestYear), Value(AgencyPattern().Match(text)),
            penalties.Count > 0 ? string.Join("，", penalties) : null, Value(Years(RequestedPenaltyPattern().Match(text))),
            FinalPattern().IsMatch(text) && !NotFinalPattern().IsMatch(text));
    }

    public static string? Amount(WrittenText whole) =>
        Head(whole) is var head && head.Read.AsSpan().IndexOfAny(CurrencyMarks) >= 0 && AmountPattern().Match(head.Read) is { Success: true } found ? head.Cut(found) : null;

    public static IEnumerable<string> Gains(WrittenText whole) => Head(whole) is var head ? GainPattern().Matches(head.Read).Select(head.Cut) : [];

    public static IEnumerable<Capture> Agencies(WrittenText whole) => AgencyPattern().Matches(whole.Read);

    private static bool IsTerm(string text, Match m)
    {
        var before = text.AsSpan(0, m.Index);
        if (before.Length >= 2 && before[^1] == IdentifierWords.YearMark && char.IsAsciiDigit(before[^2])) return true;
        return SentenceText.EndsWithAny(before, TermWords);
    }

    private static readonly string[] TermWords =
        ["徒刑", "拘役", "羈押", "收押", "延押", "緩刑", "褫奪公權", "判處", "判刑", "獲刑", "求刑", "求處", "為期", "長達"];

    private static Group Years(Match m) => m.Groups["years"] is { Success: true } years ? years : m;

    [GeneratedRegex(@"(?:民國)?\d{2,4}年\d{1,2}月(?:\d{1,2}日)?|(?:去|今)年\d{1,2}月(?:\d{1,2}日)?|\d{1,2}月(?:\d{1,2}日)?|[昨今前][（(]\d{1,2}[）)]日|\d{1,2}日|昨天|昨日|今天|今日|前天|前日|日前|去年|今年|上月|本月|上週", RegexOptions.NonBacktracking)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"(?:最高|" + MainlandPlace + "(?:第[一二三四五六])?(?:高級|中級)?)人民(?:法院|檢察院(?:第[一二三四五六]分院)?)|" + MainlandPlace + @"公安(?:廳|局(?:\p{IsCJKUnifiedIdeographs}{2,3}分局)?)|國家監察?委|\p{IsCJKUnifiedIdeographs}{2}(?:地方檢察署|地檢署|地方法院|地院|分局|地檢)|法務部調查局|\p{IsCJKUnifiedIdeographs}{2}市?調查[處站]|洗錢防制處|最高法院|最高檢察署|最高檢|[臺台]灣高等(?:法院|檢察署)|高等法院|高院|高檢署|智慧財產及商業法院|調查局|刑事警察局|刑事局|廉政署|金融監督管理委員會|金管會|證期局|銀行局|保險局|檢查局|證交所|櫃買中心|海巡署|移民署|國稅局|法務部|新北檢|(?:[北士桃竹苗中彰投雲嘉南雄橋屏宜花東基澎金]檢|北院)(?![方察舉查驗測討視])")]
    private static partial Regex AgencyPattern();

    [GeneratedRegex(Sum, RegexOptions.NonBacktracking)]
    private static partial Regex AmountPattern();

    [GeneratedRegex("(?:(?<!(?:沒收|追徵|追繳|(?<!假)扣押|查扣)[^，,。；;、]{0,6})(?:詐得|騙得|騙取|騙走|詐騙|詐取|詐貸|吸金|侵占|挪用|掏空|獲利)(?!所得)|(?<!(?:沒收|追徵|追繳|扣押|查扣)[^，,。；;、]{0,20})(?:不法|犯罪|詐騙|詐欺)所得)[^，,。；;、！？\n]{0,12}?" + Sum)]
    private static partial Regex GainPattern();

    [GeneratedRegex("有期徒刑" + Term + "|(?:判處|判刑|獲刑)(?<years>" + Term + @")|無期徒刑|死刑(?:[，,；、（(]?緩期[二兩2]年(?:執行)?)?|死緩|拘役[\d一二三四五六七八九十兩]+日|緩刑[\d一二三四五六七八九十兩]+年|(?:剝奪政治權利|並處沒收個人(?:全部|部分)?財產)(?:終身|[\d一二三四五六七八九十兩]+年|人民幣[\d,.一二三四五六七八九十兩百千萬億]+元)?|(?:併科|並處)罰金(?:新[台臺]幣|人民幣)?[\d,.一二三四五六七八九十兩百千萬億]+元|得易科罰金|易科罰金|褫奪公權[\d一二三四五六七八九十兩]+年", RegexOptions.NonBacktracking)]
    private static partial Regex PenaltyPattern();

    [GeneratedRegex("(?:具體)?求(?:刑|處)各?(?:有期徒刑)?各?(?<years>" + Term + ")|求處無期徒刑|求處死刑", RegexOptions.NonBacktracking)]
    private static partial Regex RequestedPenaltyPattern();

    [GeneratedRegex("判決確定|定讞|全案確定|確定在案")]
    private static partial Regex FinalPattern();

    [GeneratedRegex("可上訴|得上訴|可提起上訴|未定讞|未確定")]
    private static partial Regex NotFinalPattern();
}
