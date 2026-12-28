using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;

namespace Aml.Services.Cases.Intake;

public sealed record CaseTaken(CaseSummary Summary, bool Created);

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services, one for each step of the intake")]
public sealed class CaseIntake(CaseInputGathering gathering, IPublicDocuments documents, CaseDocumentsService caseDocuments, CaseService cases, StoredCases stored, BatchService batches)
{
    public async Task<(CaseTaken? Taken, DocumentsRefused? Refused)> CreateAsync(string subjectRef, TriggerEventId triggerEventId, CaseUpload upload, CancellationToken ct)
    {
        var (gathered, refused) = await gathering.GatherAsync(upload, ct).ConfigureAwait(false);
        if (gathered is null) return (null, refused);
        var givesUrls = upload.Urls.Canonical.Count > 0;
        if (givesUrls) gathered = gathering.With(gathered.Sent, (await caseDocuments.ReceiveAsync([upload.Urls], ct).ConfigureAwait(false))[0]);
        var input = gathered.ToStore();
        var asked = new NewCase(new(Guid.CreateVersion7().ToString()), subjectRef, triggerEventId);
        var (caseRecord, inserted) = await cases.CreateOrGetAsync(asked, input, attempt: null, ct).ConfigureAwait(false);
        if (givesUrls) await caseDocuments.QueueAsync(caseRecord.CaseId, inserted ? input.Files : null, ct).ConfigureAwait(false);
        var summary = (await stored.GetSummaryAsync(caseRecord.CaseId, ct).ConfigureAwait(false))! with
        {
            PageUrls = inserted ? CaseDocumentsService.Counts(input.Files) : null,
            DocumentPinning = await caseDocuments.JobAsync(caseRecord.CaseId, ct).ConfigureAwait(false),
        };
        return (new(summary, inserted), null);
    }

    public async Task<(CaseSummary? Summary, DocumentsRefused? Refused)> ReanalyzeAsync(CaseId caseId, CaseUpload upload, CancellationToken ct)
    {
        var (gathered, refused) = await gathering.GatherAsync(upload, ct).ConfigureAwait(false);
        if (gathered is null) return (null, refused);
        var reanalyzed = await cases.ReanalyzeAsync(caseId, gathered.ToStore(), ct).ConfigureAwait(false);
        return (reanalyzed is null ? null : await stored.GetSummaryAsync(caseId, ct).ConfigureAwait(false), null);
    }

    public async Task<(BatchSubmitted? Submitted, DocumentsRefused? Refused)> SubmitAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, CancellationToken ct)
    {
        var (pinned, refused) = await documents.PinAsync(items.SelectMany(i => i.DocumentIds ?? []), ct).ConfigureAwait(false);
        if (pinned is null) return (null, refused);
        var searched = new List<BatchItemRequest>();
        foreach (var item in items)
        {
            var pages = (item.DocumentIds ?? []).Select(id => DocumentSnapshots.FileName(DocumentId.Parse(id))).Distinct().ToDictionary(name => name, name => pinned[name]);
            searched.Add(await gathering.SearchedAsync(item.With(pages) with { PageUrls = null }, ct).ConfigureAwait(false));
        }
        var received = await caseDocuments.ReceiveAsync(urls, ct).ConfigureAwait(false);
        List<BatchItemRequest> gathered = [.. searched.Zip(received, (item, files) => files.Count == 0 ? item : item.With(files))];
        return (await batches.SubmitAsync(batchId => CaseAnalysisJob.Jobs(batchId, gathered), ct).ConfigureAwait(false), null);
    }
}
