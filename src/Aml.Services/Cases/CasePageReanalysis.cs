using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading;

namespace Aml.Services.Cases;

/// <summary>The routine both page-waiting jobs share, SEARCH_WEB and PIN_CASE_PAGES: read the Case, have its pages settled,
/// write one revision at most.</summary>
public static class CasePageReanalysis
{
    public const string InputSuperseded = "INPUT_SUPERSEDED";

    /// <summary>The Case, then its input, in that order: a revision written between the two reads takes this re-analysis's
    /// number, so its write is refused rather than written over newer input.</summary>
    public static async Task<(CaseRecord Basis, IReadOnlyDictionary<string, string> Files)> ReadCaseAsync(ICaseStore cases, string caseId, CancellationToken ct)
    {
        var basis = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return (basis, files);
    }

    /// <summary>Null when <paramref name="updated"/> is the input as it is, so the job writes one revision however often it runs.</summary>
    public static async Task<int?> ReanalyzeAsync(CaseService analyses, Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, CaseRecord basis,
        IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> updated, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct) =>
        updated.Count == files.Count && updated.All(f => files.TryGetValue(f.Key, out var v) && v == f.Value) ? null
            : (await analyses.ReanalyzeOnAsync(basis, readCase(updated), updated, beforeWrite, writeIfStageAnswerMissing: lastAttempt, ct).ConfigureAwait(false)).CurrentRevision;

    /// <summary>The revision a job wrote on an earlier attempt, its work held by the latest input: the earliest of the latest
    /// revisions that all hold it.</summary>
    // ponytail: one whole-analysis read a revision walked back, as ICaseStore has nothing lighter; few, as a retry is prompt.
    public static async Task<int> RevisionWrittenAsync(ICaseStore cases, string caseId, int current, Func<AnalysisRecord, bool> holds, CancellationToken ct)
    {
        var revision = current;
        while (revision > 1 && await cases.GetAnalysisAsync(caseId, revision - 1, ct).ConfigureAwait(false) is { } earlier && holds(earlier)) revision--;
        return revision;
    }

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        CaseInputSupersededException => new JobOutcome.Defer(InputSuperseded, Backoff: true),
        PagesPendingException pending => new JobOutcome.Defer(pending.Message, Backoff: false),
        _ => null,
    };
}
