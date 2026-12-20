using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Wording;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class ReportRules
{
    // A judgment's non-defendant gets a stage only from the clause naming them; a co-defendant's clause is not theirs.
    internal static LegalStage? KeywordStage(ClauseScope c) => c.Other ? null : LastStageIn(c);

    // A judgment names many besides its defendants (witnesses, account holders): for them its subjectless 起訴 is the defendants'.
    internal static bool Bystander(RulingResult ruling) => ruling.Judgment && !ruling.Defendant;

    internal static bool SaysSuspected(SentenceScope sentence) =>
        sentence.Own && (StagePatterns.Suspicion().IsMatch(sentence.Text) || StagePatterns.Group().IsMatch(sentence.Text));

    internal static StageReading Closing(RulingResult ruling, LegalStage stage, string? basis, bool bystander, bool suspected, string news, IReadOnlyList<string> names)
    {
        if (ruling.Stage is { } outcome) return new(outcome, ruling.Basis); // a judgment's order is its outcome
        // The text's investigation is the person's only when a sentence naming them says they are suspected, or it never names them.
        var underInvestigation = !bystander && (suspected || !SentenceText.MentionsAnyName(news, names))
            && SentenceText.ContainsAny(news, StageGlossary.Investigation);
        return stage == LegalStage.Unknown && underInvestigation ? new(LegalStage.Alleged, StageBasis.UnderInvestigation) : new(stage, basis);
    }

    // A conviction or an acquittal only in a sentence naming them (a judgment names many people); 提起公訴 also where the
    // text names them nowhere.
    private static LegalStage? LastStageIn(ClauseScope c)
    {
        var clause = c.Clause;
        var attributable = c.Sentence.Attributable && (!c.Bystander || c.Mine);
        var own = c.Sentence.Own && (!c.Bystander || c.Mine);
        var unnamed = c.Unnamed && c.Sentence.Attributable;
        var found = new List<(int End, LegalStage Stage)>();
        if (attributable)
        {
            Find(found, clause, StagePatterns.Dismissal(), LegalStage.Dismissed);
            Find(found, clause, StagePatterns.Indictment(), LegalStage.Indicted);
        }
        if (own || unnamed) Find(found, clause, StagePatterns.PublicProsecution(), LegalStage.Indicted);
        if (own)
        {
            Find(found, clause, StagePatterns.Conviction(), LegalStage.Convicted);
            Find(found, clause, StagePatterns.Acquittal(), LegalStage.Acquitted);
        }
        return found.Count > 0 ? found.MaxBy(f => f.End).Stage : null;
    }

    private static void Find(List<(int, LegalStage)> found, string clause, Regex pattern, LegalStage stage)
    {
        foreach (Match m in pattern.Matches(clause)) found.Add((m.Index + m.Length, stage));
    }
}
