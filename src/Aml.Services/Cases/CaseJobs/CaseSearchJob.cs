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

public sealed class CaseSearchJob(SearchService searches, HeldDocuments heldDocuments, ICaseStore cases, CaseService analyses,
    ICaseInputFiles caseFiles) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public bool Configured => searches.Configured;

    public async Task<Core.Search.SearchRun?> SubmitAsync(CaseId caseId, CancellationToken ct) =>
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { CurrentRevision: > 0 } ? await searches.QueueAsync(caseId, ct).ConfigureAwait(false) : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(SearchJob job, JobAttempt attempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId.ToString());
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        var caseId = run.CaseId;
        if (run.Status == Core.Search.SearchRunStatus.Completed) return (caseId, run.Revision);
        var (basis, files) = await CaseDocumentReanalysis.ReadCaseAsync(cases, caseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => caseFiles.Read(files).Subject, attempt, ct).ConfigureAwait(false);
        var settled = await heldDocuments.SettleAsync(run, ct).ConfigureAwait(false);
        var intent = await searches.IntentAsync(run.SearchId, ct).ConfigureAwait(false);
        var revision = await WrittenAsync(caseId, intent, basis.CurrentRevision, ct).ConfigureAwait(false)
            ?? await WriteAsync(run.SearchId, intent, basis, files, Updated(files, settled, earlierMayWrite: intent?.BasisRevision == basis.CurrentRevision), attempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, attempt, ct).ConfigureAwait(false);
        return (caseId, revision);
    }

    private async Task<int?> WriteAsync(SearchId searchId, SearchWriteIntent? earlier, Core.Cases.State.CaseRecord basis, IReadOnlyDictionary<string, string> files,
        Dictionary<string, string> updated, JobAttempt attempt, CancellationToken ct)
    {
        List<WrittenFile> written = [.. updated.Where(f => !files.TryGetValue(f.Key, out var held) || held != f.Value)
            .Select(f => new WrittenFile(f.Key, DocumentSnapshots.TextHash(f.Value)))];
        if (written.Count > 0)
            await searches.SaveIntentAsync(searchId, new SearchWriteIntent(basis.CurrentRevision, [.. written.Union(earlier?.Files ?? [])]), attempt, ct).ConfigureAwait(false);
        return await CaseDocumentReanalysis.ReanalyzeAsync(analyses, caseFiles, basis, files, updated, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
    }

    private async Task<int?> WrittenAsync(CaseId caseId, SearchWriteIntent? intent, int current, CancellationToken ct) =>
        intent is null ? null
        : (await CaseDocumentReanalysis.WrittenAsync(cases, caseId, intent.BasisRevision, current,
            a => a.Lineage?.InputFiles.Any(f => intent.Files.Contains(new WrittenFile(f.Name, f.Sha256))) == true, ct).ConfigureAwait(false))?.Revision;

    private static Dictionary<string, string> Updated(IReadOnlyDictionary<string, string> files, SettledSearch settled, bool earlierMayWrite)
    {
        var updated = new Dictionary<string, string>(files);
        var (searchId, notRead) = (settled.Run.SearchId, settled.Run.DocumentsNotRead ?? 0);
        foreach (var document in settled.Pinned.Where(p => !files.ContainsKey(DocumentSnapshots.FileName(p.DocumentId)) && !HeldAsItIs(files, p)))
            updated[DocumentSnapshots.FoundFileName(document.DocumentId)] = DocumentSnapshots.Write(document, searchId);
        if (earlierMayWrite || (LatestSearchFile.In(files)?.DocumentsNotRead ?? 0) != notRead)
            updated[LatestSearchFile.FileName] = LatestSearchFile.Write(new LatestSearch(searchId, notRead));
        return updated;
    }

    private static bool HeldAsItIs(IReadOnlyDictionary<string, string> files, DocumentRecord document) =>
        files.TryGetValue(DocumentSnapshots.FoundFileName(document.DocumentId), out var held) && held == DocumentSnapshots.Write(document, DocumentSnapshots.SearchId(held));

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CaseDocumentReanalysis.Outcome(e);
}
