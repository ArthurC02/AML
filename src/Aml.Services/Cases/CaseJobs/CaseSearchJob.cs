using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Services.Cases.CaseJobs;

internal sealed record SearchWrite(SettledSearch Settled, SearchWriteIntent? Earlier, CaseBasis Basis)
{
    public SearchId SearchId => Settled.Run.SearchId;

    public Dictionary<string, string> Updated()
    {
        var updated = new Dictionary<string, string>(Basis.Files);
        var notRead = Settled.Run.DocumentsNotRead ?? 0;
        var earlierMayWrite = Earlier?.BasisRevision == Basis.Case.CurrentRevision;
        foreach (var document in Settled.Pinned.Where(p => !Basis.Files.ContainsKey(DocumentSnapshots.FileName(p.DocumentId)) && !HeldAsItIs(p)))
            updated[DocumentSnapshots.FoundFileName(document.DocumentId)] = DocumentSnapshots.Write(document, SearchId);
        if (earlierMayWrite || (LatestSearchFile.In(Basis.Files)?.DocumentsNotRead ?? 0) != notRead)
            updated[LatestSearchFile.FileName] = LatestSearchFile.Write(new LatestSearch(SearchId, notRead));
        return updated;
    }

    public SearchWriteIntent? IntentOf(Dictionary<string, string> updated)
    {
        List<WrittenFile> written = [.. updated.Where(f => !Basis.Files.TryGetValue(f.Key, out var held) || held != f.Value)
            .Select(f => new WrittenFile(f.Key, DocumentSnapshots.TextHash(f.Value)))];
        return written.Count == 0 ? null : new(Basis.Case.CurrentRevision, [.. written.Union(Earlier?.Files ?? [])]);
    }

    private bool HeldAsItIs(DocumentRecord document) =>
        Basis.Files.TryGetValue(DocumentSnapshots.FoundFileName(document.DocumentId), out var held) && held == DocumentSnapshots.Write(document, DocumentSnapshots.SearchId(held));
}

public sealed class CaseSearchJob(SearchService searches, HeldDocuments heldDocuments, CaseDocumentReanalysis reanalysis) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public bool Configured => searches.Configured;

    public async Task<Core.Search.SearchRun?> SubmitAsync(CaseId caseId, CancellationToken ct) =>
        await reanalysis.AnalyzedCaseAsync(caseId, ct).ConfigureAwait(false) is not null ? await searches.QueueAsync(caseId, ct).ConfigureAwait(false) : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(SearchJob job, JobAttempt attempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId.ToString());
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        var caseId = run.CaseId;
        if (run.Status == Core.Search.SearchRunStatus.Completed) return (caseId, run.Revision);
        var basis = await reanalysis.BasisAsync(caseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => reanalysis.Read(basis).Subject, attempt, ct).ConfigureAwait(false);
        var settled = await heldDocuments.SettleAsync(run, ct).ConfigureAwait(false);
        var intent = await searches.IntentAsync(run.SearchId, ct).ConfigureAwait(false);
        var revision = await WrittenAsync(basis, intent, ct).ConfigureAwait(false) ?? await WriteAsync(new(settled, intent, basis), attempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, attempt, ct).ConfigureAwait(false);
        return (caseId, revision);
    }

    private async Task<int?> WriteAsync(SearchWrite write, JobAttempt attempt, CancellationToken ct)
    {
        var updated = write.Updated();
        if (write.IntentOf(updated) is { } intent) await searches.SaveIntentAsync(write.SearchId, intent, attempt, ct).ConfigureAwait(false);
        return await reanalysis.ReanalyzeAsync(write.Basis, updated, RevisionWrite.Of(attempt), ct).ConfigureAwait(false);
    }

    private async Task<int?> WrittenAsync(CaseBasis basis, SearchWriteIntent? intent, CancellationToken ct) =>
        intent is null ? null
        : (await reanalysis.WrittenAsync(basis, intent.BasisRevision,
            a => a.Lineage?.InputFiles.Any(f => intent.Files.Contains(new WrittenFile(f.Name, f.Sha256))) == true, ct).ConfigureAwait(false))?.Revision;

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CaseDocumentReanalysis.Outcome(e);
}
