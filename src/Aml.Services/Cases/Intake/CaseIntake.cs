using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;

namespace Aml.Services.Cases.Intake;

public sealed record CaseTaken(CaseSummary Summary, bool Created);

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services, one for each step of the intake")]
public sealed class CaseIntake(CaseInputGathering gathering, CaseService cases, StoredCases stored, BatchService batches, CaseDocumentsService caseDocuments)
{
    public async Task<IntakeOutcome<CaseTaken, DocumentsRefused>> CreateAsync(BatchItemRequest item, PageUrls urls, CancellationToken ct) =>
        await (await gathering.GatherAsync(item, urls, ct).ConfigureAwait(false))
            .ThenAsync(g => TakeAsync(new(item.SubjectRef, new(item.TriggerEventId)), g, urls, ct)).ConfigureAwait(false);

    public async Task<IntakeOutcome<CaseTaken, IntakeRefusal>> CreateAsync(string subjectRef, TriggerEventId triggerEventId, CaseUpload upload, CancellationToken ct) =>
        await (await gathering.GatherAsync(upload, ct).ConfigureAwait(false))
            .ThenAsync(g => TakeAsync(new(subjectRef, triggerEventId), g, upload.Urls, ct)).ConfigureAwait(false);

    public async Task<IntakeOutcome<CaseSummary?, IntakeRefusal>> ReanalyzeAsync(CaseId caseId, CaseUpload upload, CancellationToken ct) =>
        await (await gathering.GatherAsync(upload, ct).ConfigureAwait(false)).ThenAsync(async g =>
            await cases.ReanalyzeAsync(caseId, g, ct).ConfigureAwait(false) is { } c ? await stored.GetSummaryAsync(c.CaseId, ct).ConfigureAwait(false) : null)
            .ConfigureAwait(false);

    public async Task<IntakeOutcome<BatchSubmitted, DocumentsRefused>> SubmitAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, CancellationToken ct) =>
        await (await gathering.GatherAsync(items, urls, ct).ConfigureAwait(false)).ThenAsync(gathered => batches.SubmitAsync(gathered, ct)).ConfigureAwait(false);

    private async Task<CaseTaken> TakeAsync(NewCase asked, GatheredInput gathered, PageUrls urls, CancellationToken ct)
    {
        var (c, inserted) = await cases.CreateOrGetAsync(asked, gathered, RevisionWrite.Unguarded, ct).ConfigureAwait(false);
        if (urls.Canonical.Count > 0) await caseDocuments.QueueAsync(c.CaseId, inserted ? gathered.Files : null, ct).ConfigureAwait(false);
        var summary = (await stored.GetSummaryAsync(c.CaseId, ct).ConfigureAwait(false))! with
        {
            PageUrls = inserted ? CaseDocumentsService.Counts(gathered.Files) : null,
            DocumentPinning = await caseDocuments.JobAsync(c.CaseId, ct).ConfigureAwait(false),
        };
        return new(summary, inserted);
    }
}
