using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Forms;

/// <summary>What a judgment or a court's release holds, never what that means for the stage (<c>Rules.RulingRules</c>).</summary>
internal static class RulingForm
{
    private const string ItemNumerals = "一二三四五六七八九十", SeriesNumerals = "壹貳參叁肆伍陸柒捌玖拾";

    // In the reading fold, as Parse reads it, so both give one answer.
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
        if (sole) own.Add(StageGlossary.Defendant); // the order of a one-defendant judgment may say 被告無罪 without the name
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

    // The 被告 blocks above a judgment's order. The only defendant: one line in all of them, and it is theirs.
    private static (bool Defendant, bool Sole) ListedDefendants(string[] lines, int start, List<string> own)
    {
        var listed = 0;
        var defendantLines = 0;
        string? head = null;
        foreach (var l in lines.Take(start).Select(SentenceText.Compact))
        {
            head = StagePatterns.DefendantLine().IsMatch(l) ? l : StagePatterns.OtherPartyLine().IsMatch(l) ? null : head;
            defendantLines += head is not null && l.Length > 0 ? 1 : 0;
            listed += head is not null && own.Exists(n => l.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        }
        return (listed > 0, listed == 1 && defendantLines == 1);
    }

    // A release's opening. The only defendant: every 被告 of it is followed by one of the person's names, and that by no further one.
    private static (bool Defendant, bool Sole) OpeningDefendants(string[] lines, int start, List<string> own)
    {
        var ruled = Array.FindIndex(lines, 0, Math.Min(lines.Length, StageGlossary.MaxOpeningLines), l => l.Contains(StageGlossary.Pronounced, StringComparison.Ordinal));
        var opening = SentenceText.Compact(string.Join('\n', lines.Take(ruled >= 0 ? ruled + 1 : Math.Max(start, 1)))).Replace(StageGlossary.NamedAsDefendant, "", StringComparison.Ordinal);
        opening = opening.IndexOf(StageGlossary.Pronounced, StringComparison.Ordinal) is >= 0 and var at ? opening[..at] : opening; // the line may go on past the ruling
        var after = opening.Split(StageGlossary.Defendant, StageGlossary.MaxOpeningDefendants + 2).Skip(1).Take(StageGlossary.MaxOpeningDefendants).Where(a => !SentenceText.StartsWithAny(a, StageGlossary.OpeningGoesOn)).ToList();
        var compact = own.Select(SentenceText.Compact).ToList();
        var theirs = after.Select(a => compact.FirstOrDefault(n => a.StartsWith(n, StringComparison.OrdinalIgnoreCase))).ToList();
        var defendant = theirs.Exists(n => n is not null);
        return (defendant, defendant && theirs.TrueForAll(n => n is not null) && !after.Zip(theirs).Any(x => x.First[x.Second!.Length..] is var rest && SentenceText.StartsWithAny(rest, StageGlossary.ListGoesOn)));
    }

    // A release's order ends at the next heading of its series (壹、 貳、 …; the order's own items are never numbered so).
    private static int OrderEnd(string[] lines, int start, bool release)
    {
        var small = ItemNumerals.Contains(SentenceText.Compact(lines[start])[0], StringComparison.Ordinal);
        return Array.FindIndex(lines, start + 1, l => SentenceText.Compact(l) is var c && (!release ? StagePatterns.OrderEnd().IsMatch(c)
            : small ? ItemNumerals.Contains(c.FirstOrDefault(), StringComparison.Ordinal) && StagePatterns.ReleaseHeading().IsMatch(c)
            : c.Length > 1 && c[1] == '、' && SeriesNumerals.Contains(c[0], StringComparison.Ordinal)));
    }

    // A release's page may break a line inside a name, so a line ending no sentence runs on; ； joins outcomes.
    internal static string Text(RulingText t, string[] rows) => !t.Release ? string.Join('\n', rows)
        : StagePatterns.WrappedLine().Replace(string.Join('\n', rows.Select(l => SentenceText.Compact(l) is var c && (StagePatterns.OrderHeading().IsMatch(c) || StagePatterns.ReleaseHeading().IsMatch(c) || StagePatterns.TableCell().IsMatch(c)) ? l + "。" : l)), "").Replace('；', '，').Replace(';', '，');

    internal static List<int> AfterNames(RulingText t) => [.. t.Own.Where(n => n != StageGlossary.Defendant).SelectMany(n => After(t.WholeText, n))];

    private static IEnumerable<int> After(string text, string n)
    {
        for (var i = text.IndexOf(n, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(n, i + n.Length, StringComparison.OrdinalIgnoreCase)) yield return i + n.Length;
    }

    /// <summary>Per sentence, from the first clause whose subject is the person; lazy, so a reader that stops reads no further.</summary>
    internal static IEnumerable<string> SaidOfPerson(RulingText t, string[] rows)
    {
        var text = Text(t, rows);
        foreach (var (at, length) in SentenceText.Spans(text, 0, text.Length, SentenceText.SentenceEnds)) yield return SaidInSentence(t, text, at, length);
    }

    // Each clause from that one on ends in ，, whichever comma ended it.
    private static string SaidInSentence(RulingText t, string text, int at, int length)
    {
        var from = FirstClauseOfPerson(t, text, at, length);
        return from < 0 ? "" : string.Concat(text.AsSpan(from, at + length - from), "，").Replace(',', '，');
    }

    // The start of the sentence's first clause whose subject is the person; -1 when there is none.
    private static int FirstClauseOfPerson(RulingText t, string text, int at, int length)
    {
        using var clauses = SentenceText.Spans(text, at, length, SentenceText.ClauseEnds).GetEnumerator();
        var found = false;
        while (!found && clauses.MoveNext()) found = PersonIsSubject(t, text.Substring(clauses.Current.Start, clauses.Current.Length));
        return found ? clauses.Current.Start : -1;
    }

    private static bool PersonIsSubject(RulingText t, string clause) =>
        t.Own.Exists(n => clause.IndexOf(n, StringComparison.OrdinalIgnoreCase) is >= 0 and var i && StagePatterns.OrderSubject().IsMatch(clause[..i])
            && !(t.Release && StagePatterns.TriedElsewhere().Match(clause, i + n.Length) is { Success: true } e && e.Index == i + n.Length));
}
