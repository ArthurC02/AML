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
        var input = await WithNewsAsync(gathered, upload, null, ct).ConfigureAwait(false);
        var asked = new NewCase(new(Guid.CreateVersion7().ToString()), subjectRef, triggerEventId);
        var (caseRecord, inserted) = await cases.CreateOrGetAsync(asked, input, attempt: null, ct).ConfigureAwait(false);
        return (new(await SummaryAsync(caseRecord.CaseId, inserted ? input.Input : null, ct).ConfigureAwait(false), inserted), null);
    }

    private async Task<GatheredInput> WithNewsAsync(GatheredCase gathered, CaseUpload upload, CaseId? reanalysed, CancellationToken ct)
    {
        var urls = upload.Urls.With(gathered.Input.ProfileNewsUrls()) with { NotAnswered = NotPinned(upload.DocumentIds, gathered.Sent.Keys) };
        var received = (await caseDocuments.ReceiveAsync([urls], reanalysed, ct).ConfigureAwait(false))[0];
        return (received.Count == 0 ? gathered : gathering.With(gathered.Sent, received)).ToStore();
    }

    private static IReadOnlyList<DocumentId> NotPinned(IEnumerable<string>? documentIds, IEnumerable<string> files) =>
        [.. (documentIds ?? []).Select(DocumentId.Parse).ExceptBy(files, DocumentSnapshots.FileName)];

    private async Task<CaseSummary> SummaryAsync(CaseId caseId, CaseInput? analysed, CancellationToken ct) =>
        (await stored.GetSummaryAsync(caseId, ct).ConfigureAwait(false))! with
        {
            PageUrls = analysed?.DocumentOutcomes() is { } outcomes ? PageUrlCounts.Of(outcomes) : null,
            DocumentPinning = await caseDocuments.JobAsync(caseId, ct).ConfigureAwait(false),
        };

    public async Task<(CaseSummary? Summary, DocumentsRefused? Refused)> ReanalyzeAsync(CaseId caseId, CaseUpload upload, CancellationToken ct)
    {
        var (gathered, refused) = await gathering.GatherAsync(upload, ct).ConfigureAwait(false);
        if (gathered is null) return (null, refused);
        var input = await WithNewsAsync(gathered, upload, caseId, ct).ConfigureAwait(false);
        var reanalyzed = await cases.ReanalyzeAsync(caseId, input, ct).ConfigureAwait(false);
        return (reanalyzed is null ? null : await SummaryAsync(caseId, input.Input, ct).ConfigureAwait(false), null);
    }

    public async Task<(BatchSubmitted? Submitted, DocumentsRefused? Refused)> SubmitAsync(IReadOnlyList<BatchItemRequest> items, IReadOnlyList<PageUrls> urls, CancellationToken ct)
    {
        var (pinned, refused) = await documents.PinAsync(items.SelectMany(i => i.DocumentIds ?? []), ct).ConfigureAwait(false);
        if (pinned is null) return (null, refused);
        var searched = new List<BatchItemRequest>();
        foreach (var item in items)
        {
            var pages = (item.DocumentIds ?? []).Select(id => DocumentSnapshots.FileName(DocumentId.Parse(id))).Distinct().Where(pinned.ContainsKey).ToDictionary(name => name, name => pinned[name]);
            searched.Add(await gathering.SearchedAsync(item.With(pages) with { PageUrls = null }, ct).ConfigureAwait(false));
        }
        var received = await caseDocuments.ReceiveAsync([.. urls.Zip(searched, (named, item) =>
            named.With(gathering.ProfileNewsUrls(item)) with { NotAnswered = NotPinned(item.DocumentIds, item.Files.Keys) })], null, ct).ConfigureAwait(false);
        List<BatchItemRequest> gathered = [.. searched.Zip(received, (item, files) => files.Count == 0 ? item : item.With(files))];
        return (await batches.SubmitAsync(batchId => CaseAnalysisJob.Jobs(batchId, gathered), ct).ConfigureAwait(false), null);
    }
}
