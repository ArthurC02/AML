using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Services.Cases.CaseJobs;

public sealed class CaseSearchJob(SearchService searches, KeptPages keptPages, ICaseStore cases, CaseService analyses,
    ICaseInputFiles caseFiles) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public bool Configured => searches.Configured;

    /// <summary>Null for a Case unknown or without an analysis.</summary>
    public async Task<Core.Search.SearchRun?> SubmitAsync(CaseId caseId, CancellationToken ct) =>
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { CurrentRevision: > 0 } ? await searches.QueueAsync(caseId, ct).ConfigureAwait(false) : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(SearchJob job, JobAttempt attempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId.ToString());
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        var caseId = run.CaseId;
        if (run.Status == Core.Search.SearchRunStatus.Completed) return (caseId, run.Revision);
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, caseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => caseFiles.Read(files).Subject, attempt, ct).ConfigureAwait(false);
        var settled = await keptPages.SettleAsync(run, ct).ConfigureAwait(false);
        var intent = await searches.IntentAsync(run.SearchId, ct).ConfigureAwait(false);
        var revision = await WrittenAsync(caseId, intent, basis.CurrentRevision, ct).ConfigureAwait(false)
            ?? await WriteAsync(run.SearchId, intent, basis, files, Updated(files, settled, earlierMayWrite: intent?.BasisRevision == basis.CurrentRevision), attempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, attempt, ct).ConfigureAwait(false);
        return (caseId, revision);
    }

    // The intent in its own write before the Case's: a retry then knows what this attempt set out to write, and any before it.
    private async Task<int?> WriteAsync(SearchId searchId, SearchWriteIntent? earlier, Core.Cases.State.CaseRecord basis, IReadOnlyDictionary<string, string> files,
        Dictionary<string, string> updated, JobAttempt attempt, CancellationToken ct)
    {
        List<WrittenFile> written = [.. updated.Where(f => !files.TryGetValue(f.Key, out var held) || held != f.Value)
            .Select(f => new WrittenFile(f.Key, PageSnapshots.TextHash(f.Value)))];
        if (written.Count > 0)
            await searches.SaveIntentAsync(searchId, new SearchWriteIntent(basis.CurrentRevision, [.. written.Union(earlier?.Files ?? [])]), attempt, ct).ConfigureAwait(false);
        return await CasePageReanalysis.ReanalyzeAsync(analyses, caseFiles, basis, files, updated, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
    }

    // By one of the intent's files, each naming the run (no client file can: Uploads.Accepted refuses .json).
    private async Task<int?> WrittenAsync(CaseId caseId, SearchWriteIntent? intent, int current, CancellationToken ct) =>
        intent is null ? null
        : (await CasePageReanalysis.WrittenAsync(cases, caseId, intent.BasisRevision, current,
            a => a.Lineage?.InputFiles.Any(f => intent.Files.Contains(new WrittenFile(f.Name, f.Sha256))) == true, ct).ConfigureAwait(false))?.Revision;

    // A page the Case already names as a received page stays that (SOURCE_PAGE); a found page held as it is keeps its file and
    // the run that wrote it, so pages already in the input as they are, as many unread as it says, write no revision. Where an
    // earlier attempt that announced its write on this same revision may still stand before it, one is always written: that write is then refused.
    private static Dictionary<string, string> Updated(IReadOnlyDictionary<string, string> files, SettledSearch settled, bool earlierMayWrite)
    {
        var updated = new Dictionary<string, string>(files);
        var (searchId, notRead) = (settled.Run.SearchId, settled.Run.PagesNotRead ?? 0);
        foreach (var page in settled.Pinned.Where(p => !files.ContainsKey(PageSnapshots.FileName(p.PageId)) && !HeldAsItIs(files, p)))
            updated[PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page, searchId);
        if (earlierMayWrite || (LatestSearchFile.In(files)?.PagesNotRead ?? 0) != notRead)
            updated[LatestSearchFile.FileName] = LatestSearchFile.Write(new LatestSearch(searchId, notRead));
        return updated;
    }

    private static bool HeldAsItIs(IReadOnlyDictionary<string, string> files, PageRecord page) =>
        files.TryGetValue(PageSnapshots.FoundFileName(page.PageId), out var held) && held == PageSnapshots.Write(page, PageSnapshots.SearchId(held));

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CasePageReanalysis.Outcome(e);
}
