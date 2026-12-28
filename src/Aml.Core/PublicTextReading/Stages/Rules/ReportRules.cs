using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class ReportRules
{
    internal static bool Bystander(RulingResult ruling) => ruling.Judgment && !ruling.Defendant;

    internal static bool SaysSuspected(SentenceScope sentence) =>
        sentence.Own && (StagePatterns.Suspicion().IsMatch(sentence.Text) || StagePatterns.Group().IsMatch(sentence.Text));

    internal static StageReading Closing(StageReading last, bool onSuspicion, string news) =>
        last.Stage == LegalStage.Unknown && onSuspicion && SentenceText.ContainsAny(news, StageGlossary.Investigation)
            ? new(LegalStage.Alleged, StageBasis.UnderInvestigation) : last;

    internal static LegalStage? KeywordStage(ClauseScope c)
    {
        var (clause, sentence) = (c.Clause, c.Sentence);
        var attributable = sentence.Attributable && (!sentence.Bystander || c.Mine);
        var own = sentence.Own && (!sentence.Bystander || c.Mine);
        var unnamed = sentence.Unnamed && sentence.Attributable;
        if (c.Other || (!attributable && !unnamed)) return null;
        var last = new (int End, LegalStage Stage)[]
        {
            (attributable ? LastEnd(StagePatterns.Dismissal(), clause) : -1, LegalStage.Dismissed),
            (attributable ? LastEnd(StagePatterns.Indictment(), clause) : -1, LegalStage.Indicted),
            (own || unnamed ? LastEnd(StagePatterns.PublicProsecution(), clause) : -1, LegalStage.Indicted),
            (own ? LastEnd(StagePatterns.Conviction(), clause) : -1, LegalStage.Convicted),
            (own ? LastEnd(StagePatterns.Acquittal(), clause) : -1, LegalStage.Acquitted),
        }.MaxBy(f => f.End);
        return last.End < 0 ? null : last.Stage;
    }

    private static int LastEnd(Regex pattern, string clause)
    {
        var end = -1;
        foreach (var match in pattern.EnumerateMatches(clause)) end = match.Index + match.Length;
        return end;
    }
}
