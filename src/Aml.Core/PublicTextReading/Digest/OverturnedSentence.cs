using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Digest;

internal static partial class OverturnedSentence
{
    public static IReadOnlyList<NewsEvent> WithOverturned(this IReadOnlyList<NewsEvent> events)
    {
        var overturned = events.Index().Where(row => IsReversal(row.Item)).SelectMany(row => OverturnedBy(events, row.Index)).ToHashSet();
        return overturned.Count == 0 ? events : [.. events.Select((e, row) => overturned.Contains(row) ? e with { Overturned = true } : e)];
    }

    private static bool IsReversal(NewsEvent told) => told is { Type: NewsEventType.Acquittal, Certainty: NewsCertainty.Stated, Actor: not null }
        && WrittenText.ForCues(told.Quote) is var said && Reversed().IsMatch(said) && !IsOfAPart(said);

    private static IEnumerable<int> OverturnedBy(IReadOnlyList<NewsEvent> events, int reversal)
    {
        var acquittal = events[reversal];
        var sentences = Enumerable.Range(0, events.Count).Where(row => events[row] is { Type: NewsEventType.Conviction, Certainty: NewsCertainty.Stated } told
            && told.Actor == acquittal.Actor && (row < reversal || IsOfTheRulingBelow(told.Quote))).ToList();
        var anew = sentences.Exists(row => events.Take(reversal).Skip(row).Any(told => told.Type == NewsEventType.Indictment && told.Actor == acquittal.Actor));
        return !anew && IsOneSentence(sentences.ConvertAll(row => events[row]), acquittal) ? sentences.SelectMany(row => WithItsFines(events, row)) : [];
    }

    private static bool IsOneSentence(List<NewsEvent> told, NewsEvent acquittal) =>
        told.TrueForAll(one => told.TrueForAll(other => one.Covers(other) || other.Covers(one)) && CanBeOverturned(WrittenText.ForCues(one.Quote))
            && (acquittal.Offences.Count == 0 || (one.Offences.Count > 0 && one.Offences.All(acquittal.Offences.Contains))));

    private static IEnumerable<int> WithItsFines(IReadOnlyList<NewsEvent> events, int sentence) =>
        Enumerable.Range(0, events.Count).Where(row => row == sentence || (events[row] is { Type: NewsEventType.Fine, Certainty: NewsCertainty.Stated } fine
            && (fine.Actor, fine.Quote) == (events[sentence].Actor, events[sentence].Quote)));

    private static bool CanBeOverturned(string said) => !IsOfAPart(said) && !TriedAgain().IsMatch(said);

    private static bool IsOfAPart(string said) => OwnerForms.OtherCase().IsMatch(said) || Part().IsMatch(said);

    private static bool IsOfTheRulingBelow(string quote) => WrittenText.ForCues(quote) is var said && RulingBelow().IsMatch(said);

    [GeneratedRegex("(?:(?:改判|逆轉)[^，,。；無]{0,12}|撤銷(?:原|[一二]審|地院)[^。；無]{0,24}[判知告][^，,。；無]{0,12})無罪(?:確定|定讞)?(?=$|[，,。；！？」』）…])")]
    private static partial Regex Reversed();

    [GeneratedRegex("部[分份]|其中|其餘|其他|另|維持|曾|前科|就[^，,。；]{1,16}(?:改判|諭知|判決)|各罪|[一二兩三四五六七八九十0-9]罪")]
    private static partial Regex Part();

    [GeneratedRegex("(?:一審|原審|原判|地院)[^。；無]{0,40}?[判處][^。；無]{0,20}(?:刑|拘役|罰金|有罪|年|月)")]
    private static partial Regex RulingBelow();

    [GeneratedRegex("(?<!無罪)(?:確定|定讞)|發回|重新|重判|更[一二三四五]?審|改判[^，,。；]{0,12}(?:有罪|有期|徒刑|拘役|[0-9一二兩三四五六七八九十]+年)")]
    private static partial Regex TriedAgain();
}
