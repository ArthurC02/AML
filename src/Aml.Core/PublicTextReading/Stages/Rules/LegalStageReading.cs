using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class LegalStageReading
{
    internal static StageReading FromNews(string news, IReadOnlyList<string> names)
    {
        news = TextFolding.ForReading(news);
        names = [.. names.Select(TextFolding.ForReading)];
        var ruling = RulingReading.Read(RulingForm.Parse(news, names));
        if (ruling.Stage is { } outcome) return new(outcome, ruling.Basis);
        var suspected = false;
        var bystander = ReportRules.Bystander(ruling);
        var unnamed = !SentenceText.MentionsAnyName(news, names);
        var last = new StageReading(LegalStage.Unknown, null);
        foreach (var text in CjkText.Sentences(news))
        {
            var sentence = ReportForm.Scope(text, names, bystander) with { Unnamed = unnamed };
            suspected |= ReportRules.SaysSuspected(sentence);
            last = LastTransition(sentence, names, last);
        }
        return ReportRules.Closing(last, !bystander && (suspected || unnamed), news);
    }

    private static StageReading LastTransition(SentenceScope sentence, IReadOnlyList<string> names, StageReading last)
    {
        var other = false;
        foreach (var (clause, written) in ReportForm.Clauses(sentence.Text))
        {
            var mine = SentenceText.MentionsAnyName(clause, names);
            other = !mine && (other || ReportForm.OpensOnOther(written));
            last = DecisionList.FirstOf(Transitions, new(clause, mine, other, sentence)) is { } next ? new(next.Stage, next.Code) : last;
        }
        return last;
    }

    private static readonly StageRule<ClauseScope>[] Transitions =
    [
        new(StageBasis.Keyword, ReportRules.KeywordStage),
    ];
}
