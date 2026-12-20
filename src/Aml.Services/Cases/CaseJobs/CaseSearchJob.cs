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

/// <summary>The SEARCH_WEB job's Case half (external-sources.md#grounding-search-source-3).</summary>
public sealed class CaseSearchJob(SearchService searches, KeptPages keptPages, ICaseStore cases, CaseService analyses,
    ICaseInputFiles caseFiles) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public bool Configured => searches.Configured;

    /// <summary>Null for a Case unknown or without an analysis.</summary>
    public async Task<Core.Search.SearchRun?> SubmitAsync(CaseId caseId, CancellationToken ct) =>
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { CurrentRevision: > 0 } ? await searches.QueueAsync(caseId, ct).ConfigureAwait(false) : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(SearchJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId.ToString());
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        var caseId = run.CaseId;
        if (run.Status == Core.Search.SearchRunStatus.Completed) return (caseId, run.Revision);
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, caseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => caseFiles.Read(files).Subject, beforeWrite, ct).ConfigureAwait(false);
        var settled = await keptPages.SettleAsync(run, ct).ConfigureAwait(false);
        var revision = await WrittenAsync(caseId, run.SearchId, basis.CurrentRevision, ct).ConfigureAwait(false)
            ?? await WriteAsync(run.SearchId, basis, files, Found(files, settled.Pinned, run.SearchId), beforeWrite, lastAttempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, beforeWrite, ct).ConfigureAwait(false);
        return (caseId, revision);
    }

    // The intent in its own write before the Case's: a retry then knows what this attempt set out to write.
    private async Task<int?> WriteAsync(SearchId searchId, Core.Cases.State.CaseRecord basis, IReadOnlyDictionary<string, string> files,
        Dictionary<string, string> updated, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        List<WrittenFile> written = [.. updated.Where(f => !files.TryGetValue(f.Key, out var held) || held != f.Value)
            .Select(f => new WrittenFile(f.Key, PageSnapshots.TextHash(f.Value)))];
        if (written.Count > 0) await searches.SaveIntentAsync(searchId, new SearchWriteIntent(basis.CurrentRevision, written), beforeWrite, ct).ConfigureAwait(false);
        return await CasePageReanalysis.ReanalyzeAsync(analyses, caseFiles, basis, files, updated, new RevisionWrite(beforeWrite, IfStageAnswerMissing: lastAttempt), ct)
            .ConfigureAwait(false);
    }

    // The earliest revision after the intent's basis holding one of its files, each naming the run (no client file can:
    // Uploads.Accepted refuses .json); none, the intended write never happened.
    // ponytail: one whole-analysis read a revision after the basis, as ICaseStore has nothing lighter.
    private async Task<int?> WrittenAsync(CaseId caseId, SearchId searchId, int current, CancellationToken ct)
    {
        if (await searches.IntentAsync(searchId, ct).ConfigureAwait(false) is not { } intent) return null;
        var revision = intent.BasisRevision + 1;
        while (revision <= current && !await HoldsIntendedFileAsync(caseId, revision, intent, ct).ConfigureAwait(false)) revision++;
        return revision <= current ? revision : null;
    }

    private async Task<bool> HoldsIntendedFileAsync(CaseId caseId, int revision, SearchWriteIntent intent, CancellationToken ct) =>
        (await cases.GetAnalysisAsync(caseId, revision, ct).ConfigureAwait(false))?.Lineage?.InputFiles.Any(f => intent.Files.Contains(new WrittenFile(f.Name, f.Sha256))) == true;

    // A page the Case already names as a received page stays that (SOURCE_PAGE); a found page held as it is keeps its file and
    // the run that wrote it, so pages already in the input as they are write no revision.
    private static Dictionary<string, string> Found(IReadOnlyDictionary<string, string> files, IReadOnlyList<PageRecord> pinned, SearchId searchId)
    {
        var updated = new Dictionary<string, string>(files);
        foreach (var page in pinned.Where(p => !files.ContainsKey(PageSnapshots.FileName(p.PageId)) && !HeldAsItIs(files, p)))
            updated[PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page, searchId);
        return updated;
    }

    private static bool HeldAsItIs(IReadOnlyDictionary<string, string> files, PageRecord page) =>
        files.TryGetValue(PageSnapshots.FoundFileName(page.PageId), out var held) && held == PageSnapshots.Write(page, PageSnapshots.SearchId(held));

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(JobOutcome.JobNotOnThisHost);
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CasePageReanalysis.Outcome(e);
}
