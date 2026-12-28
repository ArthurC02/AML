using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.Cases.CaseJobs;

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

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> ReceiveAsync(IReadOnlyList<PageUrls> urls, CaseId? reanalysed, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var asked = urls.Select(u => u.AskedAt(now)).ToList();
        var all = asked.SelectMany(of => of).Where(p => p.Url is not null).DistinctBy(p => p.DocumentId).ToLookup(p => PageHosts.OpensOnlyWithLogin(p.Url!));
        var answered = await FoundAsync([.. all[false]], mayWait: false, ct).ConfigureAwait(false);
        var found = answered ?? [];
        foreach (var closed in all[true]) found[closed.DocumentId] = null;
        var notAsked = asked.SelectMany(of => of).Where(p => !found.ContainsKey(p.DocumentId) && (answered is null || p.Url is null)).Select(p => p.DocumentId).ToHashSet();
        foreach (var held in await HeldAsync(reanalysed, notAsked, ct).ConfigureAwait(false)) found[held.DocumentId] = held;
        return [.. asked.Select(of => of.Count == 0 ? new Dictionary<string, string>()
            : WithDocuments(new Dictionary<string, string>(), Requested(of.Select(p => answered is null ? p : p with { Url = null }), found), found))];
    }

    private async Task<IReadOnlyList<DocumentRecord>> HeldAsync(CaseId? reanalysed, HashSet<DocumentId> documentIds, CancellationToken ct)
    {
        if (reanalysed is not { } caseId || documentIds.Count == 0) return [];
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? new Dictionary<string, string>();
        return [.. documentIds.Select(DocumentSnapshots.FileName).Where(files.ContainsKey).Select(name => DocumentSnapshots.Read(files[name]))];
    }

    private async Task<Dictionary<DocumentId, DocumentRecord?>?> FoundAsync(IReadOnlyList<RequestedDocument> asked, bool mayWait, CancellationToken ct)
    {
        if (asked.Count == 0) return [];
        var unsent = asked.Select(p => p.Url).OfType<string>().ToList();
        try
        {
            await (unsent.Count > 0 ? documents.SubmitAsync(unsent, ct) : Task.CompletedTask).ConfigureAwait(false);
            return await documents.SettleAsync(asked.Select(p => p.DocumentId), mayWait ? options.DocumentWait : TimeSpan.Zero, ct).ConfigureAwait(false);
        }
        catch (PlatformUnavailableException) when (!mayWait)
        {
            PlatformTelemetry.PlatformUnavailable.Add(1);
            return null;
        }
    }

    public async Task<DocumentPinningJob?> JobAsync(CaseId caseId, CancellationToken ct) =>
        await jobs.GetByKeyAsync(CaseDocumentsJob.IdempotencyKey(caseId), ct).ConfigureAwait(false) is { BatchId: { } batchId, Item: var item }
            ? new DocumentPinningJob(item.JobId, batchId, EnumCodes.Code(item.Status), item.AnalysisRevision, item.ErrorCode)
            : null;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseDocumentsJob>(attempt.Payload) is not { CaseId: not null, DocumentIds: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        using var activity = AmlTelemetry.Source.StartActivity("PinCaseDocuments");
        activity?.SetTag("aml.case_id", job.CaseId.ToString());
        var basis = await reanalysis.BasisAsync(job.CaseId, ct).ConfigureAwait(false);
        var current = await cases.GetAnalysisAsync(job.CaseId, basis.Case.CurrentRevision, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Case {job.CaseId} has no stored revision");
        var pending = RequestedDocuments.Pending(CaseFiles.RequestedDocuments.In(basis.Files));
        if (pending.Count == 0 && !NewsPending(current)) return new JobOutcome.Done(job.CaseId, await RevisionWrittenAsync(job, current, ct).ConfigureAwait(false));
        var over = clock.GetUtcNow() >= (pending.Max(p => p.AskedAt) ?? current.CreatedAt) + options.MaxWait;
        var write = RevisionWrite.Of(attempt, RevisionTaken.Superseded) with { IfStageAnswerMissing = over || attempt.LastAttempt, IfNewsNotRead = over ? UnreadNews.WaitOver : null };
        return new JobOutcome.Done(job.CaseId, await WriteAsync(basis, pending, write, ct).ConfigureAwait(false));
    }

    private static bool NewsPending(AnalysisRecord revision) => revision.Explanation.NewsNotRead() is UnreadNews.Pending;

    private async Task<int> WriteAsync(CaseBasis basis, IReadOnlyList<RequestedDocument> pending, RevisionWrite write, CancellationToken ct)
    {
        if (pending.Count == 0) return await reanalysis.WriteAsync(basis, basis.Files, write, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var inTime = pending.Where(p => now < p.AskedAt + options.MaxWait).Select(p => p.DocumentId).ToList();
        var found = await FoundAsync(pending, mayWait: inTime.Count > 0, ct).ConfigureAwait(false) ?? [];
        if (inTime.Exists(id => !found.ContainsKey(id))) throw new DocumentsPendingException(DocumentsPending);
        var updated = WithDocuments(basis.Files, Requested(pending.Select(p => RequestedDocuments.NotSettled(p.DocumentId)), found), found);
        return await reanalysis.WriteAsync(basis, updated, write, ct).ConfigureAwait(false);
    }

    public JobOutcome? Outcome(Exception e) => e is PlatformUnavailableException ? new JobOutcome.Defer(PlatformUnavailableException.Code) : CaseDocumentReanalysis.Outcome(e);

    private static bool Settled(AnalysisRecord written, CaseDocumentsJob job) =>
        !NewsPending(written) && job.DocumentIds.All(id => written.Result.RequestedDocuments?.Any(p => p.DocumentId == id && p.Use is not null) == true);

    private async Task<int?> RevisionWrittenAsync(CaseDocumentsJob job, AnalysisRecord current, CancellationToken ct)
    {
        if (!Settled(current, job)) return null;
        var revision = current.Revision;
        while (revision > 1 && await cases.GetAnalysisAsync(job.CaseId, revision - 1, ct).ConfigureAwait(false) is { } earlier && Settled(earlier, job)) revision--;
        return revision;
    }

    private static List<RequestedDocument> Requested(IEnumerable<RequestedDocument> unread, Dictionary<DocumentId, DocumentRecord?> found) =>
        [.. unread.Select(p => found.TryGetValue(p.DocumentId, out var document) ? RequestedDocuments.Settled(p.DocumentId, document) : p)];

    private static Dictionary<string, string> WithDocuments(IReadOnlyDictionary<string, string> files, List<RequestedDocument> requested, Dictionary<DocumentId, DocumentRecord?> found)
    {
        var updated = new Dictionary<string, string>(files);
        foreach (var pinned in requested.Where(p => p.Use == DocumentOutcome.Pinned).Select(p => p.DocumentId))
            updated[DocumentSnapshots.FileName(pinned)] = DocumentSnapshots.Write(found[pinned]!);
        updated[CaseFiles.RequestedDocuments.FileName] = CaseFiles.RequestedDocuments.Write(RequestedDocuments.Merge(CaseFiles.RequestedDocuments.In(files), requested));
        return updated;
    }
}
