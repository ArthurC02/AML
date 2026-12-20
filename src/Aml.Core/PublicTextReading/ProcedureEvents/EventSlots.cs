using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>What a sentence or clause says beside its events: date, agency, amount, penalties, finality and offences.</summary>
internal sealed partial record EventSlots(string? Date, PartialDate? DateValue, string? Agency, string? Amount, string? Penalty, string? RequestedPenalty,
    bool Final, IReadOnlyList<string> Offences, IReadOnlyList<string> Categories)
{
    private const int MaxSlotText = 2000, MaxDates = 10;

    public static EventSlots Of(string text, PartialDate? published, int? latestYear, bool withOffences)
    {
        var date = DatePattern().Matches(text).Take(MaxDates).FirstOrDefault(m => !IsTerm(text, m))?.Value;
        // 求處有期徒刑10年 is the prosecutor's request, not the sentence.
        var sentenced = RequestedPenaltyPattern().Replace(text, m => TextSpacing.Blank(m.Length));
        var penalties = PenaltyPattern().Matches(sentenced).Take(5).Select(Years).Distinct(StringComparer.Ordinal).ToList();
        var offences = withOffences ? OffenceWords.Read(text) : [];
        return new(date, EventDates.Resolve(date, published, latestYear), Value(AgencyPattern().Match(text)), Value(AmountPattern().Match(text)),
            penalties.Count > 0 ? string.Join("，", penalties) : null,
            RequestedPenaltyPattern().Match(text) is { Success: true } r ? Years(r) : null,
            FinalPattern().IsMatch(text) && !NotFinalPattern().IsMatch(text),
            offences.Select(o => o.Word).ToList(), offences.Select(o => o.Category).OfType<string>().Distinct(StringComparer.Ordinal).ToList());
    }

    // A real sentence is far shorter; a run-on text of millions of characters is then read once, not once per slot pattern.
    public static string Head(string s) => TextCharacters.Head(s, MaxSlotText);

    // 有期徒刑3年6月, 拘役30日, 羈押2月: a term, not a date.
    private static bool IsTerm(string text, Match m)
    {
        var before = text.AsSpan(0, m.Index);
        if (before.Length >= 2 && before[^1] == IdentifierWords.YearMark && char.IsAsciiDigit(before[^2])) return true; // the text is read folded: no full-width digit
        return SentenceText.EndsWithAny(before, TermWords);
    }

    private static readonly string[] TermWords =
        ["徒刑", "拘役", "羈押", "收押", "延押", "緩刑", "褫奪公權", "判處", "判刑", "求刑", "求處", "為期", "長達"];

    private static string? Value(Match m) => m.Success ? m.Value : null;

    private static string Years(Match m) => m.Groups["years"].Success ? m.Groups["years"].Value : m.Value;

    // Non-backtracking, as AmountPattern: a long digit run with no 年, 月 or 日 (for an amount no 元) is read once, not once
    // from every digit in it.
    [GeneratedRegex(@"(?:民國)?\d{2,4}年\d{1,2}月(?:\d{1,2}日)?|(?:去|今)年\d{1,2}月(?:\d{1,2}日)?|\d{1,2}月(?:\d{1,2}日)?|[昨今前][（(]\d{1,2}[）)]日|\d{1,2}日|昨天|昨日|今天|今日|前天|前日|日前|去年|今年|上月|本月|上週", RegexOptions.NonBacktracking)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\p{IsCJKUnifiedIdeographs}{2}(?:地方檢察署|地檢署|地方法院|地院|分局|地檢)|法務部調查局|\p{IsCJKUnifiedIdeographs}{2}市?調查[處站]|洗錢防制處|最高法院|最高檢察署|最高檢|[臺台]灣高等(?:法院|檢察署)|高等法院|高院|高檢署|智慧財產及商業法院|調查局|刑事警察局|刑事局|廉政署|金融監督管理委員會|金管會|證期局|銀行局|保險局|檢查局|證交所|櫃買中心|海巡署|移民署|國稅局|法務部|新北檢|(?:[北士桃竹苗中彰投雲嘉南雄橋屏宜花東基澎金]檢|北院)(?![方察舉查驗測討視])")]
    private static partial Regex AgencyPattern();

    [GeneratedRegex(@"(?:逾|超過|近|約|高達|上看)?(?:新[台臺]幣|台幣|NT\$|美金|美元|人民幣|港幣|日圓)?[\d,.一二三四五六七八九十兩百千]+(?:多|餘)?[萬億]*(?:多|餘)?(?:美元|元)", RegexOptions.NonBacktracking)]
    private static partial Regex AmountPattern();

    // 判處3年 keeps only 3年 (group years): non-backtracking takes no lookbehind.
    [GeneratedRegex(@"有期徒刑[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?|(?:判處|判刑)(?<years>[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?)|無期徒刑|死刑|拘役[\d一二三四五六七八九十兩]+日|緩刑[\d一二三四五六七八九十兩]+年|併科罰金(?:新[台臺]幣)?[\d,.一二三四五六七八九十兩百千萬億]+元|得易科罰金|易科罰金|褫奪公權[\d一二三四五六七八九十兩]+年", RegexOptions.NonBacktracking)]
    private static partial Regex PenaltyPattern();

    // 求刑 is what the prosecutor asks, not a sentence; 各 asks the same term of each defendant (求處各5年, 求刑有期徒刑各5年).
    [GeneratedRegex(@"(?:具體)?求(?:刑|處)各?(?:有期徒刑)?各?(?<years>[\d一二三四五六七八九十兩]+年(?:[\d一二三四五六七八九十兩]+個?月)?)|求處無期徒刑|求處死刑", RegexOptions.NonBacktracking)]
    private static partial Regex RequestedPenaltyPattern();

    [GeneratedRegex("判決確定|定讞|全案確定|確定在案")]
    private static partial Regex FinalPattern();

    [GeneratedRegex("可上訴|得上訴|可提起上訴|未定讞|未確定")]
    private static partial Regex NotFinalPattern();
}
