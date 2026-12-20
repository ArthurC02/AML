using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class IdentifiersBeforeName
{
    private const int MaxPeel = 6;

    // 臺中市 | 45歲 | 男子 | 王大明; spaces dropped, as judgments space out titles (法　官).
    internal static void Before(string before, CollectedIdentifiers found)
    {
        var cut = before.AsSpan().LastIndexOfAny(ClauseBreaks);
        string? run = TextSpacing.RemoveWhiteSpace(before[(cut + 1)..]).TrimEnd(IdentifierWords.Possessive);
        for (var i = 0; i < MaxPeel && run is { Length: > 0 }; i++) run = Peeled(run, found);
    }

    // The run before the identifier read off its end, or null when its end is none.
    private static string? Peeled(string run, CollectedIdentifiers found)
    {
        Match m;
        if ((m = GenderBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Gender, m.Value[..1]);
        else if ((m = AgeBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Age, m.Groups["a"].Value);
        else if ((m = NationalityBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Nationality, m.Value);
        else if ((m = PlaceBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Residence, m.Groups["p"].Value);
        else if ((m = OccupationBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Occupation, m.Value);
        else return null;
        return run[..m.Index].TrimEnd(IdentifierWords.Possessive);
    }

    private static readonly SearchValues<char> ClauseBreaks = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "，,、「」『』（）()：:");

    private const string Countries = "中華民國|中國大陸|大陸|中國|香港|澳門|越南|印尼|泰國|菲律賓|馬來西亞|新加坡|日本|南韓|韓國|北韓|緬甸|柬埔寨|寮國|印度|美國|加拿大|英國|法國|德國|俄羅斯|澳洲|紐西蘭|巴西|土耳其|奈及利亞|外";
    private const string GenderNouns = "男子|女子|男性|女性|男童|女童";

    [GeneratedRegex($"(?:{GenderNouns})$")]
    private static partial Regex GenderBefore();

    // The digest reads an age off a run of identifiers (臺中市45歲男子), so a lookbehind, not a clause start, keeps a range's
    // second number (30至40, 30歲至40歲, 三、四十) and a threshold (約, 不到 not after a verb, 不足, 至少, 高達, 幾十) out.
    private const string NotThresholdOrApproximation =
        $"(?<![\\d{CjkNumerals}]|[\\d{CjkNumerals}{AgeUnits}]\\s?[{RangeMarks}]\\s?|(?<![找看想料得做辦買聽見遇拿收抓逮查追等接猜趕用吃睡])不到\\s?|(?:滿|約|逾|近|超過|未滿|年滿|不足|至少|高達|幾)\\s?)(?!(?<=[{CjkNumerals}]、)[{CjkNumerals}])";

    private const string RangeMarks = RangeSymbols + RangeWords;

    [GeneratedRegex($"{NotThresholdOrApproximation}(?<a>{IdentifierItem.AgeNumber})$")]
    private static partial Regex AgeBefore();

    [GeneratedRegex($"(?:{Countries})籍$")]
    private static partial Regex NationalityBefore();

    [GeneratedRegex($@"(?<p>(?:{IdentifierItem.Places})(?:市|縣)?(?:\p{{IsCJKUnifiedIdeographs}}{{1,3}}?[區鄉鎮])?)(?:籍)?$")]
    private static partial Regex PlaceBefore();

    private static readonly Regex OccupationBeforePattern = new($"{IdentifierItem.OccupationAlternatives}$");

    private static Regex OccupationBefore() => OccupationBeforePattern;
}
