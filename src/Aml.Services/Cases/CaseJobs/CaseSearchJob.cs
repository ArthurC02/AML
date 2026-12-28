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
        var (held, latest) = (CaseFiles.LatestSearch.In(Basis.Files), new LatestSearch(SearchId, Settled.Run.DocumentsNotRead ?? 0, Settled.Run.NotAsked()));
        var earlierMayWrite = Earlier?.BasisRevision == Basis.Case.CurrentRevision;
        foreach (var document in Settled.Pinned.Where(p => !Basis.Files.ContainsKey(DocumentSnapshots.FileName(p.DocumentId)) && !HeldAsItIs(p)))
            updated[DocumentSnapshots.FoundFileName(document.DocumentId)] = DocumentSnapshots.Write(document, SearchId);
        if (earlierMayWrite || held is null || (Settled.Run.Answered() && !held.StillHoldsAfter(latest)))
            updated[CaseFiles.LatestSearch.FileName] = CaseFiles.LatestSearch.Write(latest);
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

public sealed class SearchNotNeededException(CaseId caseId) : Exception($"Case {caseId} still waits for its pages, or came with news and is concluded: nothing is searched.");

[method: System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Injected services of one job, each used by it")]
public sealed class CaseSearchJob(SearchService searches, ISearchStore store, HeldDocuments heldDocuments, CaseDocumentReanalysis reanalysis, ICaseInputFiles caseFiles) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public async Task<SearchRun?> SubmitAsync(CaseId caseId, CancellationToken ct)
    {
        if (await reanalysis.AnalyzedCaseAsync(caseId, ct).ConfigureAwait(false) is not { } analysed) return null;
        if (await reanalysis.NeedsNoSearchAsync(analysed, ct).ConfigureAwait(false)) throw new SearchNotNeededException(caseId);
        return await searches.QueueAsync(new(Guid.NewGuid().ToString()), caseId, ct).ConfigureAwait(false);
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId.ToString());
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        if (run.Status == SearchRunStatus.Completed) return new JobOutcome.Done(run.CaseId, run.Revision);
        var basis = await reanalysis.BasisAsync(run.CaseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => caseFiles.Read(basis.Files).Subject, attempt, ct).ConfigureAwait(false);
        var settled = await heldDocuments.SettleAsync(run, ct).ConfigureAwait(false);
        var intent = await store.GetIntentAsync(run.SearchId, ct).ConfigureAwait(false);
        var revision = await WrittenAsync(basis, intent, ct).ConfigureAwait(false) ?? await WriteAsync(new(settled, intent, basis), attempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, attempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(run.CaseId, revision);
    }

    private async Task<int?> WriteAsync(SearchWrite write, JobAttempt attempt, CancellationToken ct)
    {
        var updated = write.Updated();
        if (write.IntentOf(updated) is { } intent) await searches.SaveIntentAsync(write.SearchId, intent, attempt, ct).ConfigureAwait(false);
        return await reanalysis.ReanalyzeAsync(write.Basis, updated, attempt, ct).ConfigureAwait(false);
    }

    private async Task<int?> WrittenAsync(CaseBasis basis, SearchWriteIntent? intent, CancellationToken ct) =>
        intent is null ? null
        : (await reanalysis.WrittenAsync(basis, intent.BasisRevision,
            a => a.Lineage.InputFiles.Any(f => intent.Files.Contains(new WrittenFile(f.Name, f.Sha256))), ct).ConfigureAwait(false))?.Revision;

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CaseDocumentReanalysis.Outcome(e);
}
