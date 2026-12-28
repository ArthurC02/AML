using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

public sealed class StoredCases(ICaseStore store, IJudgmentLookupStore lookups, ISearchStore searches)
{
    public async Task<CaseSummary?> GetSummaryAsync(CaseId caseId, CancellationToken ct)
    {
        var lookup = await lookups.LatestAsync(caseId, ct).ConfigureAwait(false);
        var search = await searches.LatestAsync(caseId, ct).ConfigureAwait(false);
        return await GetDetailAsync(caseId, ct).ConfigureAwait(false) is { } d
            ? CaseViews.Summary(d.Case, d.Effective) with { JudgmentLookup = LatestLookupState.Of(lookup), WebSearch = LatestSearchState.Of(search) } : null;
    }

    public async Task<CaseDetail?> GetDetailAsync(CaseId caseId, CancellationToken ct)
    {
        var caseRecord = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        if (caseRecord is null) return null;
        var effective = caseRecord.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        return new CaseDetail(caseRecord, effective, CaseViews.RevisionsLink(caseId));
    }

    public async Task<(int Revision, AlertExplanation Alert)?> GetAlertAsync(CaseId caseId, int alertNumber, int? revision, CancellationToken ct)
    {
        if ((revision ?? (await store.GetAsync(caseId, ct).ConfigureAwait(false))?.EffectiveRevision) is not { } read) return null;
        var analysis = await store.GetAnalysisAsync(caseId, read, ct).ConfigureAwait(false);
        return analysis?.Explanation.Alerts.FirstOrDefault(a => a.AlertNumber == alertNumber) is { } alert ? (read, alert) : null;
    }

    public async Task<IReadOnlyList<RevisionLine>?> GetRevisionsAsync(CaseId caseId, CancellationToken ct) =>
        await store.GetAsync(caseId, ct).ConfigureAwait(false) is null ? null : await store.RevisionsAsync(caseId, ct).ConfigureAwait(false);

    public async Task<CasePage> SearchAsync(CaseQuery query, int pageSize, (DateTimeOffset At, string Id)? after, CancellationToken ct)
    {
        var rows = await store.SearchAsync(query, after, pageSize + 1, ct).ConfigureAwait(false);
        var (page, next) = PageToken.Page(rows, pageSize, c => (c.CreatedAt, c.CaseId.ToString()));
        return new CasePage(page, next);
    }
}
