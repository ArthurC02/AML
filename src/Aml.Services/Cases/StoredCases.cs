using System.Globalization;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Ports;

namespace Aml.Services.Cases;

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected: the store of the Case, one for each kind of work on it, and the workflow")]
public sealed class StoredCases(ICaseStore store, IJudgmentLookupStore lookups, ISearchStore searches, CaseWorkflow workflow)
{
    public async Task<CaseSummary?> GetSummaryAsync(CaseId caseId, CancellationToken ct)
    {
        var (lookup, search) = (await lookups.LatestAsync(caseId, ct).ConfigureAwait(false), await searches.LatestAsync(caseId, ct).ConfigureAwait(false));
        if (await GetDetailAsync(caseId, ct).ConfigureAwait(false) is not { } d) return null;
        return CaseViews.Summary(d.Case, d.Effective) with { JudgmentLookup = LatestLookupState.Of(lookup), WebSearch = LatestSearchState.Of(search), Progress = d.Progress };
    }

    public async Task<CaseDetail?> GetDetailAsync(CaseId caseId, CancellationToken ct)
    {
        if (await store.GetStandingAsync(caseId, ct).ConfigureAwait(false) is not { Case: var caseRecord } standing) return null;
        var effective = caseRecord.EffectiveRevision is { } rev ? await store.GetAnalysisAsync(caseId, rev, ct).ConfigureAwait(false) : null;
        var latest = caseRecord.HasNewerIncompleteRevision() || effective is null ? await store.GetAnalysisAsync(caseId, caseRecord.CurrentRevision, ct).ConfigureAwait(false) : effective;
        return new CaseDetail(caseRecord, effective, CaseViews.RevisionsLink(caseId), CaseProgress.Of(standing, latest, workflow));
    }

    public async Task<CaseChanges> GetChangesAsync(long after, int size, CancellationToken ct)
    {
        var finishes = await store.FinishesAsync(after, size, ct).ConfigureAwait(false);
        var read = finishes.Count > 0 ? finishes[^1].Number : after;
        return new([.. finishes.Select(finish => finish.Change)], read.ToString(CultureInfo.InvariantCulture));
    }

    public async Task<(int Revision, AlertExplanation Alert)?> GetAlertAsync(CaseId caseId, int alertNumber, int? revision, CancellationToken ct)
    {
        if ((revision ?? (await store.GetAsync(caseId, ct).ConfigureAwait(false))?.EffectiveRevision) is not { } read) return null;
        var analysis = await store.GetAnalysisAsync(caseId, read, ct).ConfigureAwait(false);
        return analysis?.Explanation.Alerts.FirstOrDefault(a => a.AlertNumber == alertNumber) is { } alert ? (read, alert) : null;
    }

    public async Task<IReadOnlyList<RevisionLine>?> GetRevisionsAsync(CaseId caseId, NumberedPage page, CancellationToken ct) =>
        await store.GetAsync(caseId, ct).ConfigureAwait(false) is null ? null : await store.RevisionsAsync(caseId, page, ct).ConfigureAwait(false);

    public async Task<CasePage> SearchAsync(CaseQuery query, PageAsked page, CancellationToken ct)
    {
        var rows = await store.SearchAsync(query, page with { Size = page.Size + 1 }, ct).ConfigureAwait(false);
        var (cases, next) = PageToken.Page(rows, page.Size, c => (c.CreatedAt, c.CaseId.ToString()));
        return new CasePage(cases, next);
    }
}
