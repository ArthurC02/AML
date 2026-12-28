using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Forms;

internal static class RulingForm
{
    private const string ItemNumerals = "一二三四五六七八九十", SeriesNumerals = "壹貳參叁肆伍陸柒捌玖拾";

    internal static bool IsCourtRelease(string news) =>
        TextFolding.ForReading(news).Split('\n').Take(StageGlossary.MaxOrderLines).Select(SentenceText.Compact).ToList() is var lines && !lines.Contains(StageGlossary.OrderHeadingWord)
        && (lines.Exists(l => StagePatterns.OrderHeading().IsMatch(l)) || StagePatterns.CourtRelease().IsMatch(string.Concat(lines.Take(StageGlossary.MaxOpeningLines))));

    internal static RulingText? Parse(string news, IReadOnlyList<string> names)
    {
        var lines = TextFolding.ForReading(news).Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var start = Array.FindIndex(lines, l => StagePatterns.OrderHeading().IsMatch(SentenceText.Compact(l)));
        var release = start < 0 ? StagePatterns.CourtRelease().IsMatch(SentenceText.Compact(string.Join('\n', lines.Take(StageGlossary.MaxOpeningLines)))) : SentenceText.Compact(lines[start]) != StageGlossary.OrderHeadingWord;
        if (start < 0 && !release) return null;
        var own = names.Take(SentenceWords.MaxNames).Where(n => n.Length > 1).Select(TextFolding.ForReading).ToList();
        var (defendant, sole) = release ? OpeningDefendants(lines, start, own) : ListedDefendants(lines, start, own);
        if (sole) own.Add(StageGlossary.Defendant);
        var end = start < 0 ? -1 : OrderEnd(lines, start, release);
        return new()
        {
            Release = release,
            HasHeading = start >= 0,
            Block = lines[(start + 1)..Math.Min(end < 0 ? lines.Length : end, start + 1 + (release ? StageGlossary.MaxReleaseLines : StageGlossary.MaxOrderLines))],
            All = lines[..Math.Min(lines.Length, StageGlossary.MaxReleaseLines)],
            Own = own,
            Defendant = defendant,
        };
    }

    private static (bool Defendant, bool Sole) ListedDefendants(string[] lines, int start, List<string> own)
    {
        var listed = 0;
        var defendantLines = 0;
        string? head = null;
        foreach (var l in lines.Take(start).Select(SentenceText.Compact))
        {
            head = DefendantHead(l, head);
            defendantLines += head is not null && l.Length > 0 ? 1 : 0;
            listed += head is not null && own.Exists(n => l.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        }
        return (listed > 0, listed == 1 && defendantLines == 1);
    }

    private static string? DefendantHead(string line, string? above)
    {
        if (StagePatterns.DefendantLine().IsMatch(line)) return line;
        return StagePatterns.OtherPartyLine().IsMatch(line) ? null : above;
    }

    private static (bool Defendant, bool Sole) OpeningDefendants(string[] lines, int start, List<string> own)
    {
        var ruled = Array.FindIndex(lines, 0, Math.Min(lines.Length, StageGlossary.MaxOpeningLines), l => l.Contains(StageGlossary.Pronounced, StringComparison.Ordinal));
        var opening = SentenceText.Compact(string.Join('\n', lines.Take(ruled >= 0 ? ruled + 1 : Math.Max(start, 1)))).Replace(StageGlossary.NamedAsDefendant, "", StringComparison.Ordinal);
        opening = opening.IndexOf(StageGlossary.Pronounced, StringComparison.Ordinal) is >= 0 and var at ? opening[..at] : opening;
        var after = opening.Split(StageGlossary.Defendant, StageGlossary.MaxOpeningDefendants + 2).Skip(1).Take(StageGlossary.MaxOpeningDefendants).Where(a => !SentenceText.StartsWithAny(a, StageGlossary.OpeningGoesOn)).ToList();
        var compact = own.Select(SentenceText.Compact).ToList();
        var theirs = after.Select(a => compact.FirstOrDefault(n => a.StartsWith(n, StringComparison.OrdinalIgnoreCase))).ToList();
        var defendant = theirs.Exists(n => n is not null);
        return (defendant, defendant && theirs.TrueForAll(n => n is not null) && !after.Zip(theirs).Any(x => x.First[x.Second!.Length..] is var rest && SentenceText.StartsWithAny(rest, StageGlossary.ListGoesOn)));
    }

    private static int OrderEnd(string[] lines, int start, bool release)
    {
        var small = ItemNumerals.Contains(SentenceText.Compact(lines[start])[0], StringComparison.Ordinal);
        return Array.FindIndex(lines, start + 1, l => SentenceText.Compact(l) is var c && (release ? IsNextHeading(c, small) : StagePatterns.OrderEnd().IsMatch(c)));
    }

    private static bool IsNextHeading(string line, bool small) =>
        small ? ItemNumerals.Contains(line.FirstOrDefault(), StringComparison.Ordinal) && StagePatterns.ReleaseHeading().IsMatch(line)
            : line.Length > 1 && line[1] == '、' && SeriesNumerals.Contains(line[0], StringComparison.Ordinal);

    internal static string Text(RulingText t, string[] rows) => !t.Release ? string.Join('\n', rows)
        : StagePatterns.WrappedLine().Replace(string.Join('\n', rows.Select(l => SentenceText.Compact(l) is var c && (StagePatterns.OrderHeading().IsMatch(c) || StagePatterns.ReleaseHeading().IsMatch(c) || StagePatterns.TableCell().IsMatch(c)) ? l + "。" : l)), "").Replace('；', '，').Replace(';', '，');

    internal static List<int> AfterNames(RulingText t) => [.. t.Own.Where(n => n != StageGlossary.Defendant).SelectMany(n => After(t.WholeText, n))];

    private static IEnumerable<int> After(string text, string n)
    {
        for (var i = text.IndexOf(n, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(n, i + n.Length, StringComparison.OrdinalIgnoreCase)) yield return i + n.Length;
    }

    internal static IEnumerable<string> SaidOfPerson(RulingText t, string[] rows) => SentenceText.Sentences(Text(t, rows)).Select(sentence => SaidInSentence(t, sentence));

    private static string SaidInSentence(RulingText t, string sentence)
    {
        var from = FirstClauseOfPerson(t, sentence);
        return from < 0 ? "" : string.Concat(sentence.AsSpan(from), "，").Replace(',', '，');
    }

    private static int FirstClauseOfPerson(RulingText t, string sentence)
    {
        using var clauses = SentenceText.Spans(sentence, SentenceText.ClauseEnds).GetEnumerator();
        var found = false;
        while (!found && clauses.MoveNext()) found = PersonIsSubject(t, sentence.Substring(clauses.Current.Start, clauses.Current.Length));
        return found ? clauses.Current.Start : -1;
    }

    private static bool PersonIsSubject(RulingText t, string clause) =>
        t.Own.Exists(n => clause.IndexOf(n, StringComparison.OrdinalIgnoreCase) is >= 0 and var i && StagePatterns.OrderSubject().IsMatch(clause[..i])
            && !(t.Release && StagePatterns.TriedElsewhere().Match(clause, i + n.Length) is { Success: true } e && e.Index == i + n.Length));
}
