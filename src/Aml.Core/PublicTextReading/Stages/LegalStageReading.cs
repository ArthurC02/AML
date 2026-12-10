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
        var stage = LegalStage.Unknown;
        string? basis = null; // the code of the transition that last set the stage
        var ruling = RulingReading.Read(news, names);
        var suspected = false;
        var bystander = ReportRules.Bystander(ruling);
        var unnamed = !StageText.MentionsAnyName(news, names);
        foreach (var (start, length) in StageText.Spans(news, 0, news.Length, StageText.SentenceEnds))
        {
            var sentence = ReportForm.Scope(news, start, length, names, bystander);
            suspected |= ReportRules.SaysSuspected(sentence);
            var other = false; // from a clause opening on a co-defendant to the next naming the person
            foreach (var (clause, written) in ReportForm.Clauses(news, start, length))
            {
                var mine = StageText.MentionsAnyName(clause, names);
                other = !mine && (other || ReportForm.OpensOnOther(written));
                var scope = new ClauseScope(clause, mine, sentence, bystander, other, unnamed);
                if (DecisionList.FirstOf(Transitions, scope) is { } next) (stage, basis) = (next.Stage, next.Code);
            }
        }
        return ReportRules.Closing(ruling, stage, basis, bystander, suspected, news, names);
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
        foreach (var rule in rules)
            if (rule.Read(text) is { } stage) return (stage, rule.Code);
        return null;
    }

    /// <summary>For measuring rules and finding where two disagree; decisions use <see cref="FirstOf{T}"/>.</summary>
    internal static IReadOnlyList<(string Code, LegalStage? Stage)> AllOf<T>(StageRule<T>[] rules, T text) =>
        [.. rules.Select(r => (r.Code, r.Read(text)))];
}
