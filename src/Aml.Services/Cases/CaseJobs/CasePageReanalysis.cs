using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases.CaseJobs;

/// <summary>The routine the document-pinning jobs share, SEARCH_WEB, PIN_CASE_PAGES and LOOK_UP_JUDGMENTS: read the Case, have its
/// documents settled, write one revision at most.</summary>
public static class CasePageReanalysis
{
    public const string InputSuperseded = "INPUT_SUPERSEDED";

    /// <summary>The Case, then its input, in that order: a revision written between the two reads takes this re-analysis's
    /// number, so its write is refused rather than written over newer input.</summary>
    public static async Task<(CaseRecord Basis, IReadOnlyDictionary<string, string> Files)> ReadCaseAsync(ICaseStore cases, CaseId caseId, CancellationToken ct)
    {
        var basis = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return (basis, files);
    }

    // What an attempt that ended before its run was saved wrote. ponytail: one whole-analysis read a revision, as ICaseStore has nothing lighter.
    public static async Task<(int Revision, AnalysisRecord Analysis)?> WrittenAsync(ICaseStore cases, CaseId caseId, int basis, int current, Func<AnalysisRecord, bool> own, CancellationToken ct)
    {
        AnalysisRecord? found = null;
        var revision = basis;
        while ((found is null || !own(found)) && ++revision <= current) found = await cases.GetAnalysisAsync(caseId, revision, ct).ConfigureAwait(false);
        return revision <= current && found is not null ? (revision, found) : null;
    }

    /// <summary>Null when <paramref name="updated"/> is the input as it is, so the job writes one revision however often it runs.</summary>
    public static async Task<int?> ReanalyzeAsync(CaseService analyses, ICaseInputFiles caseFiles, CaseRecord basis,
        IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> updated, Func<Task>? beforeWrite, bool lastAttempt, CancellationToken ct) =>
        Same(files, updated) ? null
            : (await analyses.ReanalyzeOnAsync(basis, caseFiles.Read(updated), updated, new RevisionWrite(beforeWrite, IfStageAnswerMissing: lastAttempt), ct).ConfigureAwait(false)).CurrentRevision;

    internal static bool Same(IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> updated) =>
        updated.Count == files.Count && updated.All(f => files.TryGetValue(f.Key, out var v) && v == f.Value);

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        CaseInputSupersededException => new JobOutcome.Defer(InputSuperseded, Backoff: true),
        PagesPendingException pending => new JobOutcome.Defer(pending.Message, Backoff: false),
        _ => null,
    };
}
