using Aml.Core.Cases;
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
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { CurrentRevision: > 0 } analyzed ? analyzed : null;

    public async Task<CaseBasis> BasisAsync(CaseId caseId, CancellationToken ct)
    {
        var current = await cases.GetAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} is not stored");
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {caseId} has no stored input");
        return new(current, files);
    }

    public CaseInput Read(CaseBasis basis) => caseFiles.Read(basis.Files);

    public async Task<(int Revision, AnalysisRecord Analysis)?> WrittenAsync(CaseBasis basis, int after, Func<AnalysisRecord, bool> own, CancellationToken ct)
    {
        AnalysisRecord? found = null;
        var (revision, current) = (after, basis.Case.CurrentRevision);
        while ((found is null || !own(found)) && ++revision <= current) found = await cases.GetAnalysisAsync(basis.Case.CaseId, revision, ct).ConfigureAwait(false);
        return revision <= current && found is not null ? (revision, found) : null;
    }

    public async Task<int?> ReanalyzeAsync(CaseBasis basis, IReadOnlyDictionary<string, string> updated, RevisionWrite write, CancellationToken ct) =>
        basis.HasFiles(updated) ? null
            : (await analyses.ReanalyzeOnAsync(basis.Case, new(caseFiles.Read(updated), updated), write, ct).ConfigureAwait(false)).CurrentRevision;

    public static JobOutcome? Outcome(Exception e) => e switch
    {
        StageAnswerMissingException => new JobOutcome.Retry(StageAnswerMissingException.Code),
        CaseInputSupersededException => new JobOutcome.Defer(InputSuperseded, Backoff: true),
        DocumentsPendingException pending => new JobOutcome.Defer(pending.Message, Backoff: false),
        _ => null,
    };
}
