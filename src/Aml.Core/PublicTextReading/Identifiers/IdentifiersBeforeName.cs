using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.Ages.StatedAgeWording;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class IdentifiersBeforeName
{
    private const int MaxPeel = 6;

    internal static void Before(WrittenText before, CollectedIdentifiers found)
    {
        var cut = before.Read.AsSpan().LastIndexOfAny(ClauseBreaks);
        var run = WithoutPossessive(before.Part(cut + 1).WithoutWhiteSpace());
        for (var i = 0; i < MaxPeel && run.Read.Length > 0; i++) run = Peeled(run, found);
    }

    private static WrittenText Peeled(WrittenText text, CollectedIdentifiers found)
    {
        var run = text.Read;
        Match m;
        if ((m = GenderBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Gender, m.Value[..1]);
        else if ((m = AgeBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Age, text.Part(m.Groups["a"]));
        else if ((m = NationalityBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Nationality, text.Part(m));
        else if ((m = PlaceBefore().Match(run)).Success) found.Add(NewsIdentifierKind.Residence, text.Part(m.Groups["p"]));
        else if ((m = OccupationBefore.Match(run)).Success) found.Add(NewsIdentifierKind.Occupation, text.Part(m));
        return WithoutPossessive(text.Part(0, m.Index));
    }

    private static WrittenText WithoutPossessive(WrittenText run) => run.Part(0, run.Read.TrimEnd(IdentifierWords.Possessive).Length);

    private static readonly SearchValues<char> ClauseBreaks = SearchValues.Create(TextCharacters.CjkSentenceOrLineEnds + "，,、「」『』（）()：:");

    private const string Countries = "中華民國|中國大陸|大陸|中國|香港|澳門|越南|印尼|泰國|菲律賓|馬來西亞|新加坡|日本|南韓|韓國|北韓|緬甸|柬埔寨|寮國|印度|美國|加拿大|英國|法國|德國|俄羅斯|澳洲|紐西蘭|巴西|土耳其|奈及利亞|外";
    private const string GenderNouns = "男子|女子|男性|女性|男童|女童";

    [GeneratedRegex($"(?:{GenderNouns})$")]
    private static partial Regex GenderBefore();

    private const string NotThresholdOrApproximation =
        $"(?<![\\d{CjkNumerals}]|[\\d{CjkNumerals}{AgeUnits}]\\s?[{RangeMarks}]\\s?|(?<![找看想料得做辦買聽見遇拿收抓逮查追等接猜趕用吃睡])不到\\s?|(?:滿|約|逾|近|超過|未滿|年滿|不足|至少|高達|幾)\\s?)(?!(?<=[{CjkNumerals}]、)[{CjkNumerals}])";

    private const string RangeMarks = RangeSymbols + RangeWords;

    [GeneratedRegex($"{NotThresholdOrApproximation}(?<a>{IdentifierItem.AgeNumber})$")]
    private static partial Regex AgeBefore();

    [GeneratedRegex($"(?:{Countries})籍$")]
    private static partial Regex NationalityBefore();

    [GeneratedRegex($@"(?<p>(?:{IdentifierItem.Places})(?:市|縣)?(?:\p{{IsCJKUnifiedIdeographs}}{{1,3}}?[區鄉鎮])?)(?:籍)?$")]
    private static partial Regex PlaceBefore();

    private static readonly Regex OccupationBefore = new($"{IdentifierItem.OccupationAlternatives}$");
}
