using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;

namespace Aml.Core.Cases.Report;

public sealed record ReviewAnswer(string Number, string Item, string? Answer);

public sealed record ReviewBlock(string Title, string ScoreGroup, IReadOnlyList<ReviewAnswer> Answers);

public sealed record CandidatePage(string Identification, IReadOnlyList<ReviewBlock> Blocks);

public sealed record CaseReport(string CaseNumber, string CaseName, IReadOnlyList<CandidatePage> Candidates, ReviewBlock Overall)
{
    public required DateTimeOffset Stamp { get; init; }

    public static CaseReport Of(CaseRecord caseRecord, AnalysisRecord analysis) =>
        new(NumberOf(caseRecord, analysis.Revision), caseRecord.SubjectRef, [.. analysis.Explanation.Alerts.Select(alert => PageOf(alert, analysis.Result))], OverallAnswers.Of(analysis)) { Stamp = analysis.CreatedAt };

    private static string NumberOf(CaseRecord caseRecord, int revision) =>
        caseRecord.CaseId + (revision == caseRecord.EffectiveRevision ? "" : OverallWords.NotEffective(revision, caseRecord.EffectiveRevision));

    private static CandidatePage PageOf(AlertExplanation alert, CaseAnalysis analysis) => new(CandidateAnswers.Identification(alert),
        [CandidateAnswers.Listed(alert, analysis), .. NewsAnswers.Of(alert), .. SourceAnswers.Of(alert, analysis), CandidateAnswers.Compared(alert, analysis), CandidateAnswers.Judged(alert, analysis)]);
}
