using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal sealed class RulingText
{
    private const string ItemNumerals = "一二三四五六七八九十", SeriesNumerals = "壹貳參叁肆伍陸柒捌玖拾";

    private readonly bool headed;
    private readonly List<string> subjects;
    private readonly string[] lines, orderLines, allLines;
    private readonly int heading;
    private string? order, whole;

    private RulingText(string[] lines, int heading, IReadOnlyList<string> names)
    {
        (this.lines, this.heading, headed) = (lines, heading, heading >= 0);
        Release = !headed || TextSpacing.RemoveWhiteSpace(lines[heading]) != StageGlossary.OrderHeadingWord;
        subjects = [.. names.Take(SentenceText.MaxNames).Where(n => n.Length > 1)];
        (Defendant, var sole) = Release ? OpeningDefendants(lines, heading) : ListedDefendants(lines.Take(heading));
        if (sole) subjects.Add(StageGlossary.Defendant);
        var (first, most) = (heading + 1, Release ? StageGlossary.MaxReleaseLines : StageGlossary.MaxOrderLines);
        orderLines = lines[first..Math.Min(headed ? OrderEnd(lines, heading) : lines.Length, first + most)];
        allLines = lines[..Math.Min(lines.Length, StageGlossary.MaxReleaseLines)];
    }

    internal bool Release { get; }

    internal bool Defendant { get; }

    internal bool OnlyDefendant => subjects.Contains(StageGlossary.Defendant);

    internal (int First, int End) OrderLines => (heading + 1, heading + 1 + orderLines.Length);

    private string Order => order ??= Joined(orderLines);

    private string Whole => whole ??= Joined(allLines);

    private IEnumerable<string> Names => subjects.Where(n => n != StageGlossary.Defendant);

    internal static bool IsCourtRelease(string news)
    {
        var lines = WrittenText.ForCues(news).Split('\n').Take(StageGlossary.MaxOrderLines).Select(TextSpacing.RemoveWhiteSpace).ToList();
        return !lines.Contains(StageGlossary.OrderHeadingWord)
            && (lines.Exists(l => StagePatterns.OrderHeading().IsMatch(l)) || StagePatterns.CourtRelease().IsMatch(string.Concat(lines.Take(StageGlossary.MaxOpeningLines))));
    }

    internal static RulingText? Parse(string news, IReadOnlyList<string> names) => Parse(SearchedText.Of(news, names));

    internal static RulingText? Parse(SearchedText searched)
    {
        var lines = searched.Text.Read.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        var heading = Array.FindIndex(lines, l => StagePatterns.OrderHeading().IsMatch(TextSpacing.RemoveWhiteSpace(l)));
        return heading >= 0 || StagePatterns.CourtRelease().IsMatch(TextSpacing.RemoveWhiteSpace(string.Join('\n', lines.Take(StageGlossary.MaxOpeningLines))))
            ? new(lines, heading, searched.Names) : null;
    }

    internal RulingText For(IReadOnlyList<string> names) => new(lines, heading, names);

    internal static bool Sentences(string said) => StagePatterns.OrderSentence().IsMatch(said);

    internal static bool Acquits(string said) => WithoutRevoked(said).Contains(StageGlossary.Acquitted, StringComparison.Ordinal);

    internal static string WithoutRevoked(string said) => StagePatterns.RevokedAcquittal().Replace(said, m => TextSpacing.Blank(m.Length));

    internal StageReading? Stage() =>
        Answers().Where(a => a.Stage is not null).Select(a => (StageReading?)new StageReading(a.Stage!.Value, a.Basis)).FirstOrDefault();

    internal IEnumerable<(string Basis, LegalStage? Stage)> Answers()
    {
        yield return (StageBasis.OrderUnderHeading, Outcome(Order));
        yield return (StageBasis.ReleaseWholeText, Release && headed ? Outcome(Whole) : null);
        yield return (StageBasis.ProceedsConfiscated, Release && headed && ProceedsConfiscated() ? LegalStage.Convicted : null);
        yield return (StageBasis.SentencedByRowNumber, Release && SentencedByRowNumber() ? LegalStage.Convicted : null);
    }

    private LegalStage? Outcome(string text)
    {
        LegalStage? read = null;
        var sentences = CjkText.Sentences(text);
        for (var i = 0; i < sentences.Length && read != LegalStage.Convicted; i++) read = SentenceOutcome(sentences[i]) ?? read;
        return read;
    }

    private LegalStage? SentenceOutcome(string sentence)
    {
        if (SaidOfPerson(sentence) is not { } said) return null;
        if (Sentences(said)) return LegalStage.Convicted;
        return Acquits(said) ? LegalStage.Acquitted : null;
    }

    private string? SaidOfPerson(string sentence)
    {
        var opening = SentenceText.Spans(sentence, SentenceText.ClauseEnds).Where(c => HasPersonAsSubject(sentence.Substring(c.Start, c.Length)))
            .Select(c => (int?)c.Start).FirstOrDefault();
        return opening is { } from ? string.Concat(sentence.AsSpan(from), "，").Replace(',', '，') : null;
    }

    internal bool HasPersonAsSubject(string clause) =>
        subjects.Exists(n => clause.IndexOf(n, StringComparison.OrdinalIgnoreCase) is >= 0 and var at && StagePatterns.OrderSubject().IsMatch(clause[..at])
            && !(Release && StagePatterns.TriedElsewhere().IsMatch(clause, at + n.Length)));

    private bool ProceedsConfiscated() => CjkText.Sentences(Order)
        .Any(s => SentenceText.ContainsAny(s, StageGlossary.Confiscation) && !StagePatterns.NotTheirProceeds().IsMatch(s)
            && Names.Any(n => StageGlossary.ProceedsAfterName.Any(after => s.Contains(n + after, StringComparison.OrdinalIgnoreCase))));

    private bool SentencedByRowNumber()
    {
        var numbers = Names.SelectMany(n => SentenceText.Occurrences(Whole, n, StringComparison.OrdinalIgnoreCase).Select(at => StagePatterns.RowNumber().Match(Whole, at + n.Length)))
            .Where(m => m.Success).Select(m => Number(m.Groups[1])).ToHashSet();
        return numbers.Count > 0 && CjkText.Sentences(headed ? Order : Whole)
            .Where(s => StagePatterns.OrderSentence().IsMatch(s) && !StagePatterns.NotThisOrder().IsMatch(s))
            .SelectMany(s => StagePatterns.NumberedRows().Matches(s))
            .Any(r => Number(r.Groups[1]) is var low && (r.Groups[2].Success ? Number(r.Groups[2]) : low) is var high && numbers.Any(n => n >= low && n <= high));
    }

    private static int Number(Group digits) => int.Parse(digits.Value, CultureInfo.InvariantCulture);

    private (bool Defendant, bool Sole) ListedDefendants(IEnumerable<string> linesBeforeOrder)
    {
        var (listed, defendantLines, inDefendants) = (0, 0, false);
        foreach (var line in linesBeforeOrder.Select(TextSpacing.RemoveWhiteSpace))
        {
            inDefendants = StagePatterns.DefendantLine().IsMatch(line) || (inDefendants && !StagePatterns.OtherPartyLine().IsMatch(line));
            defendantLines += inDefendants && line.Length > 0 ? 1 : 0;
            listed += inDefendants && subjects.Exists(n => line.Contains(n, StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
        }
        return (listed > 0, listed == 1 && defendantLines == 1);
    }

    private (bool Defendant, bool Sole) OpeningDefendants(string[] lines, int heading)
    {
        var ruled = Array.FindIndex(lines, 0, Math.Min(lines.Length, StageGlossary.MaxOpeningLines), l => l.Contains(StageGlossary.Pronounced, StringComparison.Ordinal));
        var opening = TextSpacing.RemoveWhiteSpace(string.Join('\n', lines.Take(ruled >= 0 ? ruled + 1 : Math.Max(heading, 1)))).Replace(StageGlossary.NamedAsDefendant, "", StringComparison.Ordinal);
        var written = opening.Split(StageGlossary.Pronounced)[0].Split(StageGlossary.Defendant, StageGlossary.MaxOpeningDefendants + 2).Skip(1)
            .Take(StageGlossary.MaxOpeningDefendants).Where(d => !SentenceText.StartsWithAny(d, StageGlossary.OpeningGoesOn)).ToList();
        var names = subjects.ConvertAll(TextSpacing.RemoveWhiteSpace);
        var theirs = written.ConvertAll(d => names.Find(n => d.StartsWith(n, StringComparison.OrdinalIgnoreCase)));
        var alone = written.Zip(theirs).All(d => d.Second is { } name && !SentenceText.StartsWithAny(d.First.AsSpan(name.Length), StageGlossary.ListGoesOn));
        return (theirs.Exists(n => n is not null), theirs.Count > 0 && alone);
    }

    private int OrderEnd(string[] lines, int heading)
    {
        var numbered = ItemNumerals.Contains(TextSpacing.RemoveWhiteSpace(lines[heading])[0], StringComparison.Ordinal);
        var end = Array.FindIndex(lines, heading + 1, l => TextSpacing.RemoveWhiteSpace(l) is var line && (Release ? IsNextHeading(line, numbered) : StagePatterns.OrderEnd().IsMatch(line)));
        return end < 0 ? lines.Length : end;
    }

    private static bool IsNextHeading(string line, bool numbered) =>
        numbered ? ItemNumerals.Contains(line.FirstOrDefault(), StringComparison.Ordinal) && StagePatterns.ReleaseHeading().IsMatch(line)
            : line.Length > 1 && line[1] == '、' && SeriesNumerals.Contains(line[0], StringComparison.Ordinal);

    private string Joined(string[] lines)
    {
        if (!Release) return string.Join('\n', lines);
        var ended = lines.Select(l => StandsAlone(TextSpacing.RemoveWhiteSpace(l)) ? l + "。" : l);
        return StagePatterns.WrappedLine().Replace(string.Join('\n', ended), "").Replace('；', '，').Replace(';', '，');
    }

    private static bool StandsAlone(string line) =>
        StagePatterns.OrderHeading().IsMatch(line) || StagePatterns.ReleaseHeading().IsMatch(line) || StagePatterns.TableCell().IsMatch(line);
}
