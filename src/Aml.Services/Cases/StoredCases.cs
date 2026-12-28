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
        var lookup = await lookups.LatestAsync(caseId, ct).ConfigureAwait(false);
        var search = await searches.LatestAsync(caseId, ct).ConfigureAwait(false);
        if (await GetDetailAsync(caseId, ct).ConfigureAwait(false) is not { } d) return null;
        var latest = await store.GetAnalysisAsync(caseId, d.Case.CurrentRevision, ct).ConfigureAwait(false);
        return CaseViews.Summary(d.Case, d.Effective) with
        {
            DocumentPinning = d.DocumentPinning,
            JudgmentLookup = LatestLookupState.Of(lookup),
            WebSearch = LatestSearchState.Of(search),
            Step = latest is null ? null : workflow.StepAfter(latest),
        };
    }

    public async Task<CaseDetail?> GetDetailAsync(CaseId caseId, CancellationToken ct)
    {
        var pinning = await jobs.GetByKeyAsync(CaseDocumentsJob.IdempotencyKey(caseId), ct).ConfigureAwait(false) is { BatchId: { } batchId, Item: var item }
            ? new DocumentPinningJob(item.JobId, batchId, EnumCodes.Code(item.Status), item.AnalysisRevision, item.ErrorCode) : null;
        var caseRecord = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        if (caseRecord is null) return null;
        var effective = caseRecord.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        return new CaseDetail(caseRecord, effective, CaseViews.RevisionsLink(caseId), pinning);
    }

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
