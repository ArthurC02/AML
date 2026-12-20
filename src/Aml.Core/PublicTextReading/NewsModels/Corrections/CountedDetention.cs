using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Core.PublicTextReading.NewsModels.Corrections.CorrectionText;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

// An abbreviated list can refer back to a fully enumerated group of the same size.
// Use only the suspect's own original answer. No new model questions or cascading additions.
internal static class CountedDetention
{
    private static readonly Regex Count = new(@"(?:(?<prefix>等共?)|(?<![約餘逾近多數百0-9一二兩三四五六七八九十]))(?<n>[0-9一二兩三四五六七八九十]+)(?:人(?!次|份)|名|位|嫌|被告)");
    private static readonly Regex Ambiguous = new(OtherCaseWords + "|先前|曾因|前因|之前|部分|其餘|其中|分別|僅|除外|不予|聲請|聲押|駁回|撤銷|未准|停止|交保|釋放|抗告");
    private static readonly Regex Qualified = new(EventCertainty.DoubtWords + "|毋庸|之一|只有|唯有|除了|之中|半數|多數|少數|部份|主嫌|其[一二]|[0-9一二兩三四五六七八九十]+(?:人|名|位|嫌|被告)");
    // The ruling must continue the counted subject, not switch to a relative or accomplice.
    private static readonly Regex Affirmed = new(
        @"^(?:被告|嫌犯|(?:犯罪)?嫌疑人)?(?:已|業)?(?:均|皆|全數|全部|一併)?(?:經|遭|由|被)(?:[^的之\s]{0,4}(?:法院|地院)|本院|法官)(?:裁定|准予|諭知|裁准)(?:予以)?(?:羈押|收押|延押)" +
        @"|^(?:被告|嫌犯|(?:犯罪)?嫌疑人)?(?:均|皆|全數|全部|一併|裁定|准予|諭知|裁准)(?:經|遭|被|均|予以|依法|法院|法官|裁定|准予|諭知|裁准)*(?:羈押|收押|延押)", RegexOptions.NonBacktracking);

    internal static void Check(List<string> lines, List<TaggedEntity> entities, List<Question> asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> answers, List<ListedEvents> listed, Func<string, string, bool> fits)
    {
        var people = Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect").ToList();
        if (people.Count < 2 || people.All(i => listed[i].Contains(NewsEventType.Detention))) return;
        var candidates = from row in asked.Zip(answers)
                         where row.First.Whole && !row.First.CaseOnly && !listed[row.First.Entity].Contains(NewsEventType.Detention)
                         let score = row.Second.GetValueOrDefault("Detention")
                         where Strong(score) && !Contrary(row.Second, "Detention")
                         group (row.First, Score: score) by row.First.Sentence;
        var additions = from groupRows in candidates
                        where Confirmed(groupRows.Key, lines, people, entities, listed)
                        from row in groupRows
                        where fits(row.First.Form, row.First.Sentence)
                        group row by row.First.Entity;
        foreach (var (q, score) in additions.Select(g => g.MaxBy(r => r.Score)).ToList())
            listed[q.Entity].AddStated(NewsEventType.Detention, score, q.Sentence);
    }

    private static bool Confirmed(string action, List<string> lines, List<int> people, List<TaggedEntity> entities, List<ListedEvents> listed)
    {
        int at = lines.IndexOf(action);
        if (at <= 0 || at != lines.LastIndexOf(action) || !MatchesCount(action, people.Count, true) || Ambiguous.IsMatch(action)) return false;
        var named = people.Where(i => Mentions(entities[i], action)).ToList();
        if (named.Count == 0 || named.Count == people.Count || !named.All(i => listed[i].States(NewsEventType.Detention, action))) return false;
        if (!Clauses(action).Any(c => GroupActs(c.Value, named, entities))) return false;
        var earlier = lines.Take(at).Reverse().TakeWhile(s => !Ambiguous.IsMatch(s));
        return earlier.Any(s => Roster(s, people, entities, listed) && lines.IndexOf(s) == lines.LastIndexOf(s));
    }

    private static bool GroupActs(string clause, List<int> named, List<TaggedEntity> entities)
    {
        var count = Count.Match(clause);
        if (!count.Success) return false;
        var subject = clause[..count.Index];
        var predicate = clause[(count.Index + count.Length)..];
        return named.All(i => Mentions(entities[i], subject)) &&
            named.SelectMany(i => entities[i].Forms).Any(n => subject.EndsWith(n, StringComparison.Ordinal)) &&
            !Qualified.IsMatch(predicate) && Affirmed.IsMatch(predicate);
    }

    private static bool MatchesCount(string line, int size, bool abbreviated) => line.Length <= MaxQuote &&
        Count.Matches(line) is [var count] && (!abbreviated || count.Groups["prefix"].Value.StartsWith(CorrectionText.AndOthersMark)) &&
        ChineseNumerals.Parse(count.Groups["n"].Value) == size;

    private static bool Mentions(TaggedEntity person, string text) =>
        person.Forms.Any(f => text.Contains(f, StringComparison.Ordinal)) && !SentenceText.OnlyAsRelation(text, person.Forms);

    private static bool Roster(string line, List<int> people, List<TaggedEntity> entities, List<ListedEvents> listed)
    {
        if (!MatchesCount(line, people.Count, false)) return false;
        if (!Enum.GetValues<NewsEventType>().Any(t => t is not (NewsEventType.PriorRecord or NewsEventType.Detention)
            && AllState(t, line, people, listed))) return false;
        return Clauses(line).Any(c => Count.IsMatch(c.Value) && Enumerates(c.Value, people, entities));
    }

    private static bool AllState(NewsEventType type, string line, List<int> people, List<ListedEvents> listed) =>
        people.All(i => listed[i].States(type, line));

    private static string Longest(TaggedEntity person, string clause) =>
        person.Forms.Where(f => clause.Contains(f, StringComparison.Ordinal)).MaxBy(f => f.Length)!;

    private static int Holding(List<string> names, string name) => names.Count(other => other.Contains(name, StringComparison.Ordinal));

    private static bool Enumerates(string clause, List<int> people, List<TaggedEntity> entities)
    {
        if (!people.All(i => Mentions(entities[i], clause))) return false;
        var names = people.Select(i => Longest(entities[i], clause)).ToList();
        if (names.Any(n => n.Length < 2 || Holding(names, n) != 1)) return false;
        if (names.Any(n => clause.IndexOf(n, StringComparison.Ordinal) != clause.LastIndexOf(n, StringComparison.Ordinal))) return false;
        var spans = names.Select(n => (At: clause.IndexOf(n, StringComparison.Ordinal), n.Length)).OrderBy(x => x.At).ToArray();
        var end = spans[^1].At + spans[^1].Length;
        var count = Count.Match(clause);
        if (count.Index < end || !Regex.IsMatch(clause[end..count.Index], CorrectionText.CountLead)) return false;
        return spans.Zip(spans.Skip(1)).All(p => p.First.At + p.First.Length < p.Second.At &&
            Regex.IsMatch(clause[(p.First.At + p.First.Length)..p.Second.At], CorrectionText.NameJoiners));
    }
}
