using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the store of the Case, one for each kind of work on it, and the workflow")]
public sealed class StoredCases(ICaseStore store, IJobStore jobs, IJudgmentLookupStore lookups, ISearchStore searches, CaseWorkflow workflow)
{
    public async Task<CaseSummary?> GetSummaryAsync(CaseId caseId, CancellationToken ct)
    {
        if (await ReadAsync(caseId, ct).ConfigureAwait(false) is not var (d, work)) return null;
        return CaseViews.Summary(d.Case, d.Effective) with
        {
            DocumentPinning = d.DocumentPinning,
            JudgmentLookup = LatestLookupState.Of(work.Lookup),
            WebSearch = LatestSearchState.Of(work.Search),
            Progress = d.Progress,
        };
    }

    public async Task<CaseDetail?> GetDetailAsync(CaseId caseId, CancellationToken ct) => (await ReadAsync(caseId, ct).ConfigureAwait(false))?.Detail;

    private async Task<(CaseDetail Detail, CaseWork Work)?> ReadAsync(CaseId caseId, CancellationToken ct)
    {
        var pages = await jobs.GetByKeyAsync(CaseDocumentsJob.IdempotencyKey(caseId), ct).ConfigureAwait(false);
        var work = new CaseWork(await lookups.LatestAsync(caseId, ct).ConfigureAwait(false), await searches.LatestAsync(caseId, ct).ConfigureAwait(false), Failed(pages?.Item), null);
        if (await store.GetAsync(caseId, ct).ConfigureAwait(false) is not { } caseRecord) return null;
        var effective = caseRecord.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        var latest = caseRecord.HasNewerIncompleteRevision() || effective is null ? await store.GetAnalysisAsync(caseId, caseRecord.CurrentRevision, ct).ConfigureAwait(false) : effective;
        var advance = await jobs.GetByKeyAsync(CaseWorkflowJob.IdempotencyKey(caseId, caseRecord.CurrentRevision), ct).ConfigureAwait(false);
        var progress = latest is null ? CaseProgress.BeforeAnalysis(caseRecord) : CaseProgress.After(latest, workflow, work with { Advance = Failed(advance?.Item) });
        return (new CaseDetail(caseRecord, effective, CaseViews.RevisionsLink(caseId), progress, Pinning(pages)), work);
    }

    private static FailedWork? Failed(JobItem? job) => job is null ? null : CaseWork.Failed(job.Status == JobStatus.DeadLetter, job.ErrorCode, job.CompletedAt);

    private static DocumentPinningJob? Pinning((BatchId? BatchId, JobItem Item)? job) =>
        job is { BatchId: { } batchId, Item: var item } ? new(item.JobId, batchId, EnumCodes.Code(item.Status), item.AnalysisRevision, item.ErrorCode) : null;

    public async Task<(int Revision, AlertExplanation Alert)?> GetAlertAsync(CaseId caseId, int alertNumber, int? revision, CancellationToken ct)
    {
        if ((revision ?? (await store.GetAsync(caseId, ct).ConfigureAwait(false))?.EffectiveRevision) is not { } read) return null;
        var analysis = await store.GetAnalysisAsync(caseId, read, ct).ConfigureAwait(false);
        return analysis?.Explanation.Alerts.FirstOrDefault(a => a.AlertNumber == alertNumber) is { } alert ? (read, alert) : null;
    }

    public async Task<IReadOnlyList<RevisionLine>?> GetRevisionsAsync(CaseId caseId, CancellationToken ct) =>
        await store.GetAsync(caseId, ct).ConfigureAwait(false) is null ? null : await store.RevisionsAsync(caseId, ct).ConfigureAwait(false);

    public async Task<CasePage> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct)
    {
        var rows = await store.SearchAsync(query, page with { Size = page.Size + 1 }, ct).ConfigureAwait(false);
        var (cases, next) = PageToken.Page(rows, page.Size, c => (c.CreatedAt, c.CaseId.ToString()));
        return new CasePage(cases, next);
    }
}
