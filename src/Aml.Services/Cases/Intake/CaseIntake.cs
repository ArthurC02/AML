using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;

namespace Aml.Services.Cases.Intake;

public sealed record CaseTaken(CaseSummary Summary, bool Created);

/// <summary>A request's input taken in once gathered (<see cref="CaseInputGathering"/>): a Case created or re-analysed, or a batch queued.</summary>
public sealed class CaseIntake(CaseInputGathering gathering, CaseService cases, StoredCases stored, BatchService batches, CasePagesService casePages)
{
    public async Task<IntakeOutcome<CaseTaken, PagesRefused>> CreateAsync(BatchItemRequest item, PageUrls urls, CancellationToken ct) =>
        await (await gathering.GatherAsync(item, urls, ct).ConfigureAwait(false))
            .ThenAsync(g => TakeAsync(item.SubjectRef, new(item.TriggerEventId), g, urls, ct)).ConfigureAwait(false);

    public async Task<IntakeOutcome<CaseTaken, IntakeRefusal>> CreateAsync(string subjectRef, TriggerEventId triggerEventId, CaseUpload upload, CancellationToken ct) =>
        await (await gathering.GatherAsync(upload, ct).ConfigureAwait(false))
            .ThenAsync(g => TakeAsync(subjectRef, triggerEventId, g, upload.Urls, ct)).ConfigureAwait(false);

    /// <summary>Taken as null for an unknown Case.</summary>
    public async Task<IntakeOutcome<CaseSummary?, IntakeRefusal>> ReanalyzeAsync(CaseId caseId, CaseUpload upload, CancellationToken ct) =>
        await (await gathering.GatherAsync(upload, ct).ConfigureAwait(false)).ThenAsync(async g =>
            await cases.ReanalyzeAsync(caseId, g.Input, ct, g.Files).ConfigureAwait(false) is { } c ? await stored.GetSummaryAsync(c.CaseId, ct).ConfigureAwait(false) : null)
            .ConfigureAwait(false);

    public async Task<IntakeOutcome<BatchSubmitted, PagesRefused>> SubmitAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, CancellationToken ct) =>
        await (await gathering.GatherAsync(items, urls, ct).ConfigureAwait(false)).ThenAsync(gathered => batches.SubmitAsync(gathered, ct)).ConfigureAwait(false);

    private async Task<CaseTaken> TakeAsync(string subjectRef, TriggerEventId triggerEventId, GatheredInput gathered, PageUrls urls, CancellationToken ct)
    {
        var (c, inserted) = await cases.CreateOrGetAsync(subjectRef, triggerEventId, gathered.Input, ct, gathered.Files).ConfigureAwait(false);
        // The pages still being read go to the Case's job; a Case that already existed is asked of its stored input.
        if (urls.Canonical.Count > 0) await casePages.QueueAsync(c.CaseId, inserted ? gathered.Files : null, ct).ConfigureAwait(false);
        var summary = (await stored.GetSummaryAsync(c.CaseId, ct).ConfigureAwait(false))! with
        {
            PageUrls = inserted ? CasePagesService.Counts(gathered.Files) : null,
            PageReading = await casePages.JobAsync(c.CaseId, ct).ConfigureAwait(false),
        };
        return new(summary, inserted);
    }
}
