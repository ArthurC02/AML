using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;

namespace Aml.Core.Cases.Report;

public sealed record ReviewAnswer(string Number, string Item, string? Answer);

public sealed record ReviewBlock(string Title, string ScoreGroup, IReadOnlyList<ReviewAnswer> Answers);

public sealed record CandidatePage(string Identification, IReadOnlyList<ReviewBlock> Blocks);

public sealed record CaseReport(string CaseNumber, string CaseName, IReadOnlyList<CandidatePage> Candidates, ReviewBlock Overall)
{
    public required DateTimeOffset Stamp { get; init; }

    public static CaseReport Of(CaseRecord caseRecord, AnalysisRecord analysis, CaseProgress? progress = null)
    {
        var alerts = analysis.Explanation.Alerts;
        var notChecked = analysis.Revision == caseRecord.CurrentRevision ? progress?.NotRecordedIn(analysis) ?? [] : [];
        List<JudgedCandidate> judged = [.. alerts.Select(alert => new JudgedCandidate(alert, analysis.Result))];
        return new(NumberOf(caseRecord, analysis.Revision) + StateOf(progress), caseRecord.SubjectRef, [.. alerts.Zip(judged, (alert, candidate) => PageOf(alert, candidate, analysis.Result))],
            OverallAnswers.Of(analysis, judged, notChecked))
        { Stamp = analysis.CreatedAt };
    }

    private static string StateOf(CaseProgress? progress) => progress switch
    {
        { State: ProgressState.Running } => OverallWords.StillRunning,
        { Step: null, Problem: not null } => OverallWords.LastAnalysisFailed,
        _ => "",
    };

    private static string NumberOf(CaseRecord caseRecord, int revision) =>
        caseRecord.CaseId + (revision == caseRecord.EffectiveRevision ? "" : OverallWords.NotEffective(revision, caseRecord.EffectiveRevision));

    private static CandidatePage PageOf(AlertExplanation alert, JudgedCandidate judged, CaseAnalysis analysis) => new(judged.Key.ToString(),
        [CandidateAnswers.Listed(judged), .. NewsAnswers.Of(alert), .. SourceAnswers.Of(alert, analysis), CandidateAnswers.Compared(judged), CandidateAnswers.Judged(judged, analysis)]);
}
