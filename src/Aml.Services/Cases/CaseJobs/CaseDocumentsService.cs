using Aml.Contracts.Cases;
using Aml.Core.Cases;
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
public sealed class CaseDocumentsService(ICaseStore cases, CaseDocumentReanalysis reanalysis, IPublicDocuments documents,
    CaseDocumentsOptions options, TimeProvider clock) : IJobHandler
{
    public const string DocumentsPending = "CASE_DOCUMENTS_PENDING";

    public string JobType => JobTypes.PinCaseDocuments;

    public async Task<IReadOnlyDictionary<string, string>> ReceiveAsync(CaseId caseId, IEnumerable<string> canonicalUrls, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var asked = canonicalUrls.Select(url => RequestedDocument.Asked(url, now)).DistinctBy(p => p.DocumentId).ToList();
        if (asked.Count == 0) return new Dictionary<string, string>();
        var behindLogin = asked.ToLookup(p => PageHosts.OpensOnlyWithLogin(p.Url!));
        var answered = await FoundAsync([.. behindLogin[false]], mayWait: false, ct).ConfigureAwait(false);
        var found = answered ?? await HeldAsync(caseId, behindLogin[false], ct).ConfigureAwait(false);
        foreach (var closed in behindLogin[true]) found[closed.DocumentId] = null;
        return WithDocuments(new Dictionary<string, string>(), Settled(asked, found, sent: answered is not null), found);
    }

    private async Task<Dictionary<DocumentId, DocumentRecord?>> HeldAsync(CaseId caseId, IEnumerable<RequestedDocument> asked, CancellationToken ct)
    {
        var files = await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false) ?? new Dictionary<string, string>();
        return asked.Select(p => p.DocumentId).Where(id => files.ContainsKey(DocumentSnapshots.FileName(id)))
            .ToDictionary(id => id, id => (DocumentRecord?)DocumentSnapshots.Read(files[DocumentSnapshots.FileName(id)]));
    }

    private static List<RequestedDocument> Settled(IEnumerable<RequestedDocument> asked, Dictionary<DocumentId, DocumentRecord?> found, bool sent)
    {
        var left = sent ? asked.Select(p => p with { Url = null }) : asked;
        return [.. left.Select(p => found.TryGetValue(p.DocumentId, out var document) ? RequestedDocuments.Settled(p.DocumentId, document) : p)];
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CaseWorkflowJob>(attempt.Payload) is not { CaseId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        using var activity = AmlTelemetry.Source.StartActivity("PinCaseDocuments");
        activity?.SetTag("aml.case_id", job.CaseId.ToString());
        var basis = await reanalysis.BasisAsync(job.CaseId, ct).ConfigureAwait(false);
        if (basis.Case.CurrentRevision != job.Revision) return new JobOutcome.Done();
        var asked = await cases.GetAnalysisAsync(job.CaseId, job.Revision, ct).ConfigureAwait(false);
        var pending = RequestedDocuments.Pending(CaseFiles.RequestedDocuments.In(basis.Files));
        var over = clock.GetUtcNow() >= (pending.Max(p => p.AskedAt) ?? asked!.CreatedAt) + options.MaxWait;
        var write = new RevisionWrite(attempt.BeforeWrite, IfStageAnswerMissing: over || attempt.LastAttempt) { IfNewsNotRead = over ? UnreadNews.WaitOver : null };
        return new JobOutcome.Done(await WriteAsync(basis, pending, write, ct).ConfigureAwait(false));
    }

    private async Task<int> WriteAsync(CaseBasis basis, IReadOnlyList<RequestedDocument> pending, RevisionWrite write, CancellationToken ct)
    {
        if (pending.Count == 0) return await reanalysis.WriteAsync(basis, basis.Files, write, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var inTime = pending.Where(p => now < p.AskedAt + options.MaxWait).Select(p => p.DocumentId).ToList();
        var answered = await FoundAsync(pending, mayWait: inTime.Count > 0, ct).ConfigureAwait(false);
        var found = answered ?? [];
        if (inTime.Exists(id => !found.ContainsKey(id))) throw new DocumentsPendingException(DocumentsPending);
        var settled = Settled(pending, found, sent: answered is not null).Select(p => p.Use is null ? p.NotSettled() : p).ToList();
        return await reanalysis.WriteAsync(basis, WithDocuments(basis.Files, settled, found), write, ct).ConfigureAwait(false);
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

    public JobOutcome? Outcome(Exception e) => e is PlatformUnavailableException ? new JobOutcome.Defer(PlatformUnavailableException.Code) : CaseDocumentReanalysis.Outcome(e);

    private static Dictionary<string, string> WithDocuments(IReadOnlyDictionary<string, string> files, List<RequestedDocument> requested, Dictionary<DocumentId, DocumentRecord?> found)
    {
        var updated = new Dictionary<string, string>(files);
        foreach (var pinned in requested.Where(p => p.Use == DocumentOutcome.Pinned).Select(p => p.DocumentId))
            updated[DocumentSnapshots.FileName(pinned)] = DocumentSnapshots.Write(found[pinned]!);
        updated[CaseFiles.RequestedDocuments.FileName] = CaseFiles.RequestedDocuments.Write(RequestedDocuments.Merge(CaseFiles.RequestedDocuments.In(files), requested));
        return updated;
    }
}
