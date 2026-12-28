using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Services.Cases.CaseJobs;

public sealed record CaseBasis(CaseRecord Case, IReadOnlyDictionary<string, string> Files)
{
    public bool HasFiles(IReadOnlyDictionary<string, string> updated) =>
        updated.Count == Files.Count && updated.All(f => Files.TryGetValue(f.Key, out var v) && v == f.Value);
}

public sealed class CaseDocumentReanalysis(ICaseStore cases, CaseService analyses, ICaseInputFiles caseFiles)
{
    public const string InputSuperseded = "INPUT_SUPERSEDED";

    public async Task<CaseRecord?> AnalyzedCaseAsync(CaseId caseId, CancellationToken ct) =>
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { } stored && stored.HasRevision() ? stored : null;

    public async Task<bool> NeedsNoSearchAsync(CaseRecord analysed, CancellationToken ct)
    {
        var latest = (await cases.GetAnalysisAsync(analysed.CaseId, analysed.CurrentRevision, ct).ConfigureAwait(false))!.Result;
        if (latest.AwaitsDocuments()) return true;
        return latest.IsConcluded() && caseFiles.Read((await BasisAsync(analysed.CaseId, ct).ConfigureAwait(false)).Files).HoldsNews();
    }

    public async Task<CaseBasis> BasisAsync(CaseId caseId, CancellationToken ct)
    {
        var current = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return new(current, files);
    }

    public async Task<AnalysisRecord?> WrittenAsync(CaseBasis basis, int after, Func<AnalysisRecord, bool> own, CancellationToken ct) =>
        await Enumerable.Range(after + 1, basis.Case.CurrentRevision - after).ToAsyncEnumerable()
            .Select(async (int revision, CancellationToken token) => await cases.GetAnalysisAsync(basis.Case.CaseId, revision, token).ConfigureAwait(false))
            .FirstOrDefaultAsync(found => found is not null && own(found), ct).ConfigureAwait(false);

    public async Task<int?> ReanalyzeAsync(CaseBasis basis, IReadOnlyDictionary<string, string> updated, JobAttempt attempt, CancellationToken ct) =>
        basis.HasFiles(updated) ? null : await WriteAsync(basis, updated, RevisionWrite.Of(attempt, RevisionTaken.Superseded), ct).ConfigureAwait(false);

    public async Task<int> WriteAsync(CaseBasis basis, IReadOnlyDictionary<string, string> files, RevisionWrite write, CancellationToken ct) =>
        (await analyses.AnalyzeAsync(basis.Case, new(caseFiles.Read(files), files), write, ct).ConfigureAwait(false)).Case.CurrentRevision;

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        CaseInputSupersededException => new JobOutcome.Defer(InputSuperseded),
        DocumentsPendingException pending => new JobOutcome.Defer(pending.Message),
        SourceAwaitedException awaited => awaited.Outcome,
        _ => null,
    };
}
