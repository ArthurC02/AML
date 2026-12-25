using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

/// <summary>The read side of Case state: Cases, their revisions and hits as stored.</summary>
public sealed class StoredCases(ICaseStore store, IJudgmentLookupStore lookups, ISearchStore searches)
{
    public Task<CaseRecord?> GetAsync(CaseId caseId, CancellationToken ct) => store.GetAsync(caseId, ct);

    public Task<AnalysisRecord?> GetAnalysisAsync(CaseId caseId, int revision, CancellationToken ct) => store.GetAnalysisAsync(caseId, revision, ct);

    public async Task<CaseSummary?> GetSummaryAsync(CaseId caseId, CancellationToken ct)
    {
        // The runs before the Case: one read as completed has written its revision, which the Case read after it holds.
        var lookup = await lookups.LatestAsync(caseId, ct).ConfigureAwait(false);
        var search = await searches.LatestAsync(caseId, ct).ConfigureAwait(false);
        return await GetDetailAsync(caseId, ct).ConfigureAwait(false) is { } d
            ? CaseViews.Summary(d.Case, d.Effective) with { JudgmentLookup = LatestLookupState.Of(lookup), WebSearch = LatestSearchState.Of(search) } : null;
    }

    public async Task<CaseDetail?> GetDetailAsync(CaseId caseId, CancellationToken ct)
    {
        var c = await store.GetAsync(caseId, ct).ConfigureAwait(false);
        if (c is null) return null;
        var effective = c.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        return new CaseDetail(c, effective, CaseViews.RevisionsLink(caseId));
    }

    public async Task<(int Revision, HitExplanation Hit)?> GetHitAsync(CaseId caseId, int hitNumber, int? revision, CancellationToken ct)
    {
        var rev = revision ?? (await store.GetAsync(caseId, ct).ConfigureAwait(false))?.EffectiveRevision;
        if (rev is not { } r) return null;
        var hit = (await store.GetAnalysisAsync(caseId, r, ct).ConfigureAwait(false))?.Explanation?.Hits.FirstOrDefault(h => h.HitNumber == hitNumber);
        return hit is null ? null : (r, hit);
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
