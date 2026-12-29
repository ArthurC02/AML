using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.Cases.Report.OverallWords;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.Cases.Report;

internal sealed class OverallAnswers
{
    private const int First = 37;

    private static readonly string[] LabelsInOrder =
        [ResultLabels.Match, ResultLabels.ReviewLeaningMatch, ResultLabels.Review, ResultLabels.ReviewLeaningNoMatch, ResultLabels.NoMatch];

    private readonly CaseAnalysis _analysis;
    private readonly IReadOnlyList<JudgedCandidate> _candidates;
    private readonly IReadOnlyList<SourceNotChecked> _notChecked;
    private readonly string _label;

    private OverallAnswers(AnalysisRecord analysis, IReadOnlyList<JudgedCandidate> candidates, IReadOnlyList<SourceNotChecked> notChecked)
    {
        (_analysis, _label) = (analysis.Result, ResultLabels.Of(analysis.CaseResult));
        (_candidates, _notChecked) = (candidates, notChecked);
    }

    public static ReviewBlock Of(AnalysisRecord analysis, IReadOnlyList<JudgedCandidate> candidates, IReadOnlyList<SourceNotChecked> notChecked)
    {
        var all = new OverallAnswers(analysis, candidates, notChecked);
        var external = ExternalMaterial.Of(candidates, analysis.Result, notChecked) + (analysis.Explanation.SharedEvents is { } events ? ToldByMoreThanOne(events) : "");
        string[] answers = [all.Result(), all.InternalMaterial(), external, all.Weighing(), all.Grounds(), all.Conclusion()];
        return new(Title, "4", CandidateAnswers.Numbered(First, Questions.Zip(answers)));
    }

    private string None => NoCandidates(ExternalMaterial.NotRead(_analysis));

    private string Result()
    {
        var byLabel = _candidates.CountBy(judged => judged.Label).OrderBy(count => Array.IndexOf(LabelsInOrder, count.Key)).Select(count => LabelCount(count.Key, count.Value));
        var counted = _candidates.Count == 0 ? None : Counted(_candidates.Count, byLabel);
        return Sentence(JoinParts([PageSays(_analysis.IsComplete() ? _label : _label + IncompleteMark, counted), .. Gaps()]));
    }

    private string InternalMaterial()
    {
        if (_candidates.Count == 0) return NothingCompared(None);
        var listed = _candidates.Where(judged => !judged.Key.IsOfDocument).Select(judged => PageWith(judged.Page, judged.Key.ToString())).ToList();
        var documents = PagesOf(judged => judged.Key.IsOfDocument);
        return Sentence(JoinParts([_candidates[0].CustomerMaterial(), .. listed.Count > 0 ? [ListRecords(listed)] : (string[])[], .. documents is null ? [] : (string[])[NoListRecord(documents)]]));
    }

    private string Weighing()
    {
        if (_candidates.Count == 0) return NothingCompared(None);
        var supported = Naming(judged => judged.Supporting());
        var opposed = Naming(judged => judged.Against());
        var neither = PagesOf(judged => !judged.Supporting().Any() && !judged.Against().Any());
        return Sentence(JoinParts([.. supported.Count > 0 ? [WithSupport(supported)] : (string[])[], .. opposed.Count > 0 ? [WithConflict(opposed)] : (string[])[],
            .. neither is null ? [] : (string[])[WithNeither(neither)]]));
    }

    private string Grounds()
    {
        var grounds = _candidates.GroupBy(judged => judged.Grounds()).Select(group => PageSays(Pages(group.Select(judged => judged.Page)), group.Key));
        string[] said = [.. grounds, .. Gaps()];
        return string.Concat((said.Length == 0 ? [None] : said).Select(Sentence));
    }

    private string Conclusion()
    {
        var steps = CandidateSteps().Concat(MaterialSteps()).ToList();
        return CaseConcluded(_label) + (steps.Count == 0 ? NothingLeft : string.Concat(steps));
    }

    private IEnumerable<string> CandidateSteps()
    {
        if (PagesOf(judged => judged.Result == ScreeningAssessment.Hit) is { } hits) yield return HumansDecide(hits);
        if (PagesOf(judged => judged is { Result: ScreeningAssessment.Review, IsMatch: true }) is { } matched) yield return ConfirmConditions(matched);
        if (PagesOf(judged => judged is { Result: ScreeningAssessment.Review, IsMatch: false }) is { } open) yield return JudgeIdentity(open);
        var pending = _candidates.Where(judged => !judged.LeavesNothingToReview).SelectMany(judged => judged.PendingVerifications).Distinct().Select(CandidateWords.Reason).OfType<string>().ToList();
        if (pending.Count > 0) yield return PendingVerifications(Join(pending));
    }

    private IEnumerable<string> MaterialSteps()
    {
        if (!_analysis.IsComplete()) yield return AnalyseAgain(Join(Gaps()));
        if (ExternalMaterial.NotRead(_analysis) is { } notRead) yield return ReadByHand(notRead);
        foreach (var unread in ExternalMaterial.NewsNotRead(_candidates)) yield return ReadByHand(unread);
        if (_analysis.JudgmentLookup is { Complete: false }) yield return LookUpByHand;
        if (_analysis.LatestSearch?.NotChecked() is { Count: > 0 }) yield return SearchByHand;
        foreach (var gap in _notChecked) yield return CheckByHand(gap);
    }

    private IEnumerable<string> Gaps()
    {
        if (_analysis.NotEvaluatedProfiles.Count > 0) yield return NotEvaluated(_analysis.NotEvaluatedProfiles.Select(key => key.ToString()));
        if (_analysis.UnreadCandidateRows is { Count: > 0 } lines) yield return UnreadRows(lines);
    }

    private string? PagesOf(Func<JudgedCandidate, bool> asked) => _candidates.Where(asked).Select(judged => judged.Page).ToList() is { Count: > 0 } pages ? Pages(pages) : null;

    private List<string> Naming(Func<JudgedCandidate, IEnumerable<string>> evidence) =>
        [.. _candidates.Where(judged => evidence(judged).Any()).Select(judged => PageWith(judged.Page, Join(evidence(judged))))];
}
