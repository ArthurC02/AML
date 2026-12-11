using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Services.Cases;

/// <summary>The SEARCH_WEB job's Case half (external-sources.md#grounding-search-source-3).</summary>
public sealed class CaseSearchJob(SearchService searches, ICaseStore cases, CaseService analyses,
    Func<IReadOnlyDictionary<string, string>, CaseInput> readCase) : IJobHandler
{
    public string JobType => JobTypes.SearchWeb;

    public bool Configured => searches.Configured;

    /// <summary>Null for a Case unknown or without an analysis.</summary>
    public async Task<Core.Search.SearchRun?> SubmitAsync(string caseId, CancellationToken ct) =>
        await cases.GetAsync(caseId, ct).ConfigureAwait(false) is { CurrentRevision: > 0 } ? await searches.QueueAsync(caseId, ct).ConfigureAwait(false) : null;

    public async Task<(string CaseId, int? Revision)> RunAsync(SearchJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("SearchWeb");
        activity?.SetTag("aml.search_id", job.SearchId);
        var run = await searches.GetAsync(job.SearchId, ct).ConfigureAwait(false);
        if (run.Status == Core.Search.SearchRunStatus.Completed) return (run.CaseId, run.Revision);
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, run.CaseId, ct).ConfigureAwait(false);
        run = await searches.SearchOnceAsync(run, () => readCase(files).Subject, beforeWrite, ct).ConfigureAwait(false);
        var settled = await searches.SettleAsync(run, ct).ConfigureAwait(false);

        // A page the Case already names as a received page stays that (SOURCE_PAGE); pages already in the input as they are write no revision.
        var updated = new Dictionary<string, string>(files);
        foreach (var page in settled.Pinned.Where(p => !files.ContainsKey(PageSnapshots.FileName(p.PageId))))
            updated[PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page);
        var revision = await CasePageReanalysis.ReanalyzeAsync(analyses, readCase, basis, files, updated, beforeWrite, lastAttempt, ct).ConfigureAwait(false);
        await searches.CompleteAsync(settled, revision, beforeWrite, ct).ConfigureAwait(false);
        return (run.CaseId, revision);
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (!Configured) return new JobOutcome.DeadLetter(BatchService.JobNotOnThisHost);
        if (JobPayload.Read<SearchJob>(attempt.Payload) is not { SearchId: not null } job) return new JobOutcome.DeadLetter(BatchService.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => SearchService.Outcome(e) ?? CasePageReanalysis.Outcome(e);
}
