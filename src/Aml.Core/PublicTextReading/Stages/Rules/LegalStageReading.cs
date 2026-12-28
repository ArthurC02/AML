using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class LegalStageReading
{
    internal static StageReading FromNews(string? news, IReadOnlyList<string> names)
    {
        if (news is null) return new(LegalStage.Unknown, null);
        news = TextFolding.ForReading(news);
        names = [.. names.Select(TextFolding.ForReading)];
        var ruling = RulingReading.Read(news, names);
        if (ruling.Stage is { } outcome) return new(outcome, ruling.Basis);
        var suspected = false;
        var bystander = ReportRules.Bystander(ruling);
        var unnamed = !SentenceText.MentionsAnyName(news, names);
        var last = new StageReading(LegalStage.Unknown, null);
        foreach (var text in SentenceText.Sentences(news))
        {
            var sentence = ReportForm.Scope(text, names, bystander);
            suspected |= ReportRules.SaysSuspected(sentence);
            last = LastTransition(new(sentence, bystander, unnamed), names, last);
        }
        return ReportRules.Closing(last, !bystander && (suspected || unnamed), news);
    }

    private readonly record struct SentenceContext(SentenceScope Sentence, bool Bystander, bool Unnamed);

    private static StageReading LastTransition(SentenceContext context, IReadOnlyList<string> names, StageReading last)
    {
        var other = false;
        foreach (var (clause, written) in ReportForm.Clauses(context.Sentence.Text))
        {
            var mine = SentenceText.MentionsAnyName(clause, names);
            other = !mine && (other || ReportForm.OpensOnOther(written));
            var scope = new ClauseScope(clause, mine, context.Sentence, context.Bystander, other, context.Unnamed);
            last = DecisionList.FirstOf(Transitions, scope) is { } next ? new(next.Stage, next.Code) : last;
        }
        return last;
    }

    private static readonly StageRule<ClauseScope>[] Transitions =
    [
        new(StageBasis.Keyword, ReportRules.KeywordStage),
    ];
}
