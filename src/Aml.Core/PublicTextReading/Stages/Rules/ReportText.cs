using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Wording;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal sealed class ReportText(string news, IReadOnlyList<string> names, bool bystander)
{
    private readonly string[] sentences = CjkText.Sentences(news);
    private readonly bool unnamed = !SentenceText.MentionsAnyName(news, names);

    internal StageReading Stage()
    {
        LegalStage? last = null;
        foreach (var sentence in sentences) last = LastKeyword(sentence) ?? last;
        if (last is { } stage) return new(stage, StageBasis.Keyword);
        return !bystander && UnderInvestigation() ? new(LegalStage.Alleged, StageBasis.UnderInvestigation) : new(LegalStage.Unknown, null);
    }

    private bool UnderInvestigation() => SentenceText.ContainsAny(news, StageGlossary.Investigation)
        && (unnamed || sentences.Any(s => SentenceText.MentionsAnyName(s, names) && (StagePatterns.Suspicion().IsMatch(s) || StagePatterns.Group().IsMatch(s))));

    private LegalStage? LastKeyword(string sentence)
    {
        LegalStage? last = null;
        var (own, other) = (SentenceText.MentionsAnyName(sentence, names), false);
        foreach (var (clause, written) in Clauses(sentence))
        {
            var mine = SentenceText.MentionsAnyName(clause, names);
            other = !mine && (other || SentenceText.StartsWithAny(written.AsSpan().TrimStart(), StageGlossary.OtherPersonOpeners));
            var theirs = !other && (!bystander || (own && mine));
            last = (theirs ? Keyword(clause, own) : null) ?? last;
        }
        return last;
    }

    private static IEnumerable<(string Read, string Written)> Clauses(string sentence)
    {
        string? pronounced = null;
        foreach (var (at, size) in SentenceText.Spans(sentence, SentenceText.ClauseEnds))
        {
            var clause = sentence.Substring(at, size);
            yield return (pronounced + clause, clause);
            pronounced = clause.EndsWith(StageGlossary.Pronounced, StringComparison.Ordinal) ? clause : null;
        }
    }

    private LegalStage? Keyword(string clause, bool own)
    {
        var last = new (int End, LegalStage Stage)[]
        {
            (LastEnd(StagePatterns.Dismissal(), clause), LegalStage.Dismissed),
            (LastEnd(StagePatterns.Indictment(), clause), LegalStage.Indicted),
            (own || unnamed ? LastEnd(StagePatterns.PublicProsecution(), clause) : -1, LegalStage.Indicted),
            (own ? LastEnd(StagePatterns.Conviction(), clause) : -1, LegalStage.Convicted),
            (own ? LastEnd(StagePatterns.Acquittal(), clause) : -1, LegalStage.Acquitted),
        }.MaxBy(found => found.End);
        return last.End < 0 ? null : last.Stage;
    }

    private static int LastEnd(Regex pattern, string clause)
    {
        var end = -1;
        foreach (var match in pattern.EnumerateMatches(clause)) end = match.Index + match.Length;
        return end;
    }
}
