using System.Text.Json;
using Aml.Contracts.Cases;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Cases.CaseJobs;

public sealed record CaseDocumentsJob(CaseId CaseId, IReadOnlyList<DocumentId> DocumentIds, DateTimeOffset RequestedAt);

public sealed record CaseDocumentsOptions : DocumentWaits
{
    public void Validate(TimeSpan batchTimeout) => ValidateWaits(batchTimeout, "CaseDocuments");
}

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected stores and services that receive and pin documents")]
public sealed class CaseDocumentsService(IJobStore jobs, ICaseStore cases, CaseDocumentReanalysis reanalysis, IPublicDocuments documents,
    CaseDocumentsOptions options, TimeProvider clock) : IJobHandler
{
    public const string DocumentsPending = "CASE_DOCUMENTS_PENDING";

    public string JobType => JobTypes.PinCaseDocuments;

    public static IdempotencyKey IdempotencyKey(CaseId caseId) => new($"{JobTypes.PinCaseDocuments}:{caseId}");

    public static PageUrlCounts? Counts(IReadOnlyDictionary<string, string> files) =>
        RequestedDocuments.In(files) is { Count: > 0 } requested ? PageUrlCounts.Of(requested) : null;

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> ReceiveAsync(IReadOnlyList<PageUrls> urls, CancellationToken ct)
    {
        var all = urls.SelectMany(u => u.Canonical).ToList();
        if (all.Count == 0) return [.. urls.Select(_ => new Dictionary<string, string>())];
        await documents.SubmitAsync(all, ct).ConfigureAwait(false);
        var found = await documents.SettleAsync(all.Select(DocumentId.Of), TimeSpan.Zero, ct).ConfigureAwait(false);
        return [.. urls.Select(u => u.Canonical.Count == 0 ? new Dictionary<string, string>()
            : WithDocuments(new Dictionary<string, string>(), Requested(u.Canonical.Select(DocumentId.Of), found, waitOver: false), found))];
    }

    public async Task QueueAsync(CaseId caseId, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        files ??= await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        var pending = RequestedDocuments.Pending(files is null ? [] : RequestedDocuments.In(files));
        if (pending.Count == 0) return;
        var now = clock.GetUtcNow();
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.PinCaseDocuments, new BatchId(Guid.CreateVersion7().ToString()), IdempotencyKey(caseId),
            JsonSerializer.Serialize(new CaseDocumentsJob(caseId, pending, now), AmlJson.Options), caseId);
        await jobs.EnqueueAsync([job], now, ct).ConfigureAwait(false);
    }

    public async Task<DocumentPinningJob?> JobAsync(CaseId caseId, CancellationToken ct) =>
        await jobs.GetByKeyAsync(IdempotencyKey(caseId), ct).ConfigureAwait(false) is { BatchId: { } batchId, Item: var item }
            ? new DocumentPinningJob(item.JobId, batchId, EnumCodes.Code(item.Status), item.AnalysisRevision, item.ErrorCode)
            : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(CaseDocumentsJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("PinCaseDocuments");
        activity?.SetTag("aml.case_id", job.CaseId.ToString());
        var basis = await reanalysis.BasisAsync(job.CaseId, ct).ConfigureAwait(false);
        if (Settled(RequestedDocuments.In(basis.Files), job.DocumentIds))
            return (job.CaseId, await RevisionWrittenAsync(job, basis.Case.CurrentRevision, ct).ConfigureAwait(false));
        var waitOver = clock.GetUtcNow() >= job.RequestedAt + options.MaxWait;
        var found = await documents.SettleAsync(job.DocumentIds, waitOver ? TimeSpan.Zero : options.DocumentWait, ct).ConfigureAwait(false);
        if (!waitOver && job.DocumentIds.Any(id => !found.ContainsKey(id))) throw new DocumentsPendingException(DocumentsPending);
        var updated = WithDocuments(basis.Files, Requested(job.DocumentIds, found, waitOver: true), found);
        return (job.CaseId, await reanalysis.ReanalyzeAsync(basis, updated, new(beforeWrite, IfStageAnswerMissing: lastAttempt), ct).ConfigureAwait(false));
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseDocumentsJob>(attempt.Payload) is not { CaseId: not null, DocumentIds: [_, ..] } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => CaseDocumentReanalysis.Outcome(e);

    private static bool Settled(IReadOnlyList<RequestedDocument>? requested, IReadOnlyList<DocumentId> documentIds) =>
        requested is not null && documentIds.All(id => requested.Any(p => p.DocumentId == id && p.Use is not null));

    private async Task<int> RevisionWrittenAsync(CaseDocumentsJob job, int current, CancellationToken ct)
    {
        var revision = current;
        while (revision > 1 && await cases.GetAnalysisAsync(job.CaseId, revision - 1, ct).ConfigureAwait(false) is { } earlier
            && Settled(earlier.Result.RequestedDocuments, job.DocumentIds)) revision--;
        return revision;
    }

    private static List<RequestedDocument> Requested(IEnumerable<DocumentId> documentIds, Dictionary<DocumentId, DocumentRecord?> found, bool waitOver) =>
        [.. documentIds.Distinct()
            .Select(id => found.TryGetValue(id, out var document) ? RequestedDocuments.Settled(id, document) : RequestedDocuments.Unsettled(id, waitOver))];

    private static Dictionary<string, string> WithDocuments(IReadOnlyDictionary<string, string> files, List<RequestedDocument> requested, Dictionary<DocumentId, DocumentRecord?> found)
    {
        var current = files.Any(f => RequestedDocuments.IsFile(f.Key)) ? RequestedDocuments.In(files) : null;
        var updated = new Dictionary<string, string>(files);
        foreach (var document in requested.Where(p => p.Use == DocumentOutcome.Pinned))
            updated[DocumentSnapshots.FileName(document.DocumentId)] = DocumentSnapshots.Write(found[document.DocumentId]!);
        updated[RequestedDocuments.FileName] = RequestedDocuments.Write(RequestedDocuments.Merge(current, requested));
        return updated;
    }
}
