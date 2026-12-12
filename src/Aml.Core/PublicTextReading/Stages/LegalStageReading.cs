using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Stages;

/// <summary>A ruling's order wins over the clauses (watchlist-and-adverse-information.md#stage-from-attached-news).</summary>
/// <remarks>ponytail: keyword heuristic, kept to the rules the vote with the stage models needs.</remarks>
internal static class LegalStageReading
{
    internal static StageReading FromNews(string? news, IReadOnlyList<string> names)
    {
        if (news is null) return new(LegalStage.Unknown, null);
        news = TextFolding.ForReading(news);
        names = [.. names.Select(TextFolding.ForReading)];
        var ruling = RulingReading.Read(news, names);
        var suspected = false;
        var bystander = ReportRules.Bystander(ruling);
        var unnamed = !StageText.MentionsAnyName(news, names);
        (LegalStage Stage, string? Basis) last = (LegalStage.Unknown, null); // the stage and code of the transition that last set it
        foreach (var (start, length) in StageText.Spans(news, 0, news.Length, StageText.SentenceEnds))
        {
            var sentence = ReportForm.Scope(news, start, length, names, bystander);
            suspected |= ReportRules.SaysSuspected(sentence);
            last = LastTransition(news, start, length, names, new(sentence, bystander, unnamed), last);
        }
        return ReportRules.Closing(ruling, last.Stage, last.Basis, bystander, suspected, news, names);
    }

    private readonly record struct SentenceContext(SentenceScope Sentence, bool Bystander, bool Unnamed);

    // The transition the sentence's last speaking clause makes, else the one before the sentence.
    private static (LegalStage Stage, string? Basis) LastTransition(string news, int start, int length, IReadOnlyList<string> names,
        SentenceContext context, (LegalStage Stage, string? Basis) last)
    {
        var other = false; // from a clause opening on a co-defendant to the next naming the person
        foreach (var (clause, written) in ReportForm.Clauses(news, start, length))
        {
            var mine = StageText.MentionsAnyName(clause, names);
            other = !mine && (other || ReportForm.OpensOnOther(written));
            var scope = new ClauseScope(clause, mine, context.Sentence, context.Bystander, other, context.Unnamed);
            last = DecisionList.FirstOf(Transitions, scope) is { } next ? (next.Stage, next.Code) : last;
        }
        return last;
    }

    private static readonly StageRule<ClauseScope>[] Transitions =
    [
        new(StageBasis.Keyword, ReportRules.KeywordStage),
    ];
}

internal static class DecisionList
{
    internal static (LegalStage Stage, string Code)? FirstOf<T>(StageRule<T>[] rules, T text)
    {
        (LegalStage Stage, string Code)? first = null;
        for (var i = 0; i < rules.Length && first is null; i++) first = rules[i].Read(text) is { } stage ? (stage, rules[i].Code) : null;
        return first;
    }
}
