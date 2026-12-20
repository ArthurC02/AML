using System.Text.Json;
using Aml.Contracts.Cases;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Services.Cases.CaseJobs;

/// <summary>The PIN_CASE_PAGES job's payload: never a URL, a name or anything else of the customer.</summary>
public sealed record CasePagesJob(CaseId CaseId, IReadOnlyList<PageId> PageIds, DateTimeOffset RequestedAt);

public sealed record CasePagesOptions
{
    /// <summary>CasePages:MaxWaitMinutes; past it the pages still PENDING are PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>CasePages:PageWaitSeconds, 30 s as the search's: most fetches end within it.</summary>
    public TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(30);

    public void Validate(TimeSpan batchTimeout) => PageReceiving.ValidateWaits(MaxWait, PageWait, batchTimeout, "CasePages");
}

/// <summary>A Case's pageUrls (external-sources.md#received-url-source-2): the request never waits for a fetch.</summary>
public sealed class CasePagesService(IJobStore jobs, ICaseStore cases, CaseService analyses, IReceivedPages pages,
    ICaseInputFiles caseFiles, CasePagesOptions options, TimeProvider clock) : IJobHandler
{
    public const string PagesPending = "CASE_PAGES_PENDING";

    public string JobType => JobTypes.PinCasePages;

    public static IdempotencyKey IdempotencyKey(CaseId caseId) => new($"{JobTypes.PinCasePages}:{caseId}");

    public static PageUrlCounts? Counts(IReadOnlyDictionary<string, string> files) =>
        RequestedPages.In(files) is { Count: > 0 } requested ? PageUrlCounts.Of(requested) : null;

    /// <summary>All URLs of one request submitted in one call; nothing of a Case reaches the pages' host.</summary>
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> ReceiveAsync(IReadOnlyList<PageUrls> urls, CancellationToken ct)
    {
        var all = urls.SelectMany(u => u.Canonical).ToList();
        if (all.Count == 0) return [.. urls.Select(_ => new Dictionary<string, string>())];
        await pages.SubmitAsync(all, transient: false, ct).ConfigureAwait(false);
        var found = await pages.SettleAsync(all.Select(PageId.Of), TimeSpan.Zero, ct).ConfigureAwait(false);
        return [.. urls.Select(u => u.Canonical.Count == 0 ? new Dictionary<string, string>()
            : Files(u.Canonical.Select(PageId.Of), found, waitOver: false, new Dictionary<string, string>(StringComparer.Ordinal), null))];
    }

    public async Task QueueAsync(CaseId caseId, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        files ??= await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        var pending = RequestedPages.Pending(files is null ? [] : RequestedPages.In(files));
        if (pending.Count == 0) return;
        var now = clock.GetUtcNow();
        var job = new NewJob(new JobId(Guid.CreateVersion7().ToString()), JobTypes.PinCasePages, new BatchId(Guid.CreateVersion7().ToString()), IdempotencyKey(caseId),
            JsonSerializer.Serialize(new CasePagesJob(caseId, pending, now), AmlJson.Options), caseId);
        await jobs.EnqueueAsync([job], now, ct).ConfigureAwait(false);
    }

    public async Task<PageReadingJob?> JobAsync(CaseId caseId, CancellationToken ct) =>
        await jobs.GetByKeyAsync(IdempotencyKey(caseId), ct).ConfigureAwait(false) is { BatchId: { } batchId, Item: var item }
            ? new PageReadingJob(item.JobId, batchId, EnumCodes.Code(item.Status), item.AnalysisRevision, item.ErrorCode)
            : null;

    public async Task<(CaseId CaseId, int? Revision)> RunAsync(CasePagesJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("PinCasePages");
        activity?.SetTag("aml.case_id", job.CaseId.ToString());
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, job.CaseId, ct).ConfigureAwait(false);
        if (Settled(RequestedPages.In(files), job.PageIds))
            return (job.CaseId, await RevisionWrittenAsync(job, basis.CurrentRevision, ct).ConfigureAwait(false));
        var waitOver = clock.GetUtcNow() >= job.RequestedAt + options.MaxWait;
        var found = await pages.SettleAsync(job.PageIds, waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        if (!waitOver && job.PageIds.Any(id => !found.ContainsKey(id))) throw new PagesPendingException(PagesPending);
        var updated = Files(job.PageIds.Distinct(), found, waitOver: true, new Dictionary<string, string>(files),
            files.Any(f => RequestedPages.IsFile(f.Key)) ? RequestedPages.In(files) : null);
        return (job.CaseId, await CasePageReanalysis.ReanalyzeAsync(analyses, caseFiles, basis, files, updated,
            new RevisionWrite(beforeWrite, IfStageAnswerMissing: lastAttempt), ct).ConfigureAwait(false));
    }

    public async Task<JobOutcome> RunAsync(JobAttempt attempt, CancellationToken ct)
    {
        if (JobPayload.Read<CasePagesJob>(attempt.Payload) is not { CaseId: not null, PageIds: [_, ..] } job) return new JobOutcome.DeadLetter(JobOutcome.InvalidPayload);
        var (caseId, revision) = await RunAsync(job, attempt.BeforeWrite, attempt.LastAttempt, ct).ConfigureAwait(false);
        return new JobOutcome.Done(caseId, revision);
    }

    public JobOutcome? Outcome(Exception e) => CasePageReanalysis.Outcome(e);

    // One job a Case (IdempotencyKey) settles its pages, no client file can (Uploads.Accepted refuses .json): all settled, it wrote.
    private static bool Settled(IReadOnlyList<RequestedPage>? requested, IReadOnlyList<PageId> pageIds) =>
        requested is not null && pageIds.All(id => requested.Any(p => p.PageId == id && p.Use is not null));

    // The revision an earlier attempt wrote, its pages settled in the latest input: the earliest of the latest revisions that all settle them.
    // ponytail: one whole-analysis read a revision walked back, as ICaseStore has nothing lighter; few, as a retry is prompt.
    private async Task<int> RevisionWrittenAsync(CasePagesJob job, int current, CancellationToken ct)
    {
        var revision = current;
        while (revision > 1 && await cases.GetAnalysisAsync(job.CaseId, revision - 1, ct).ConfigureAwait(false) is { } earlier
            && Settled(earlier.Result.RequestedPages, job.PageIds)) revision--;
        return revision;
    }

    // An id missing from found is still PENDING.
    private static Dictionary<string, string> Files(IEnumerable<PageId> pageIds, Dictionary<PageId, PageRecord?> found, bool waitOver,
        Dictionary<string, string> files, IReadOnlyList<RequestedPage>? current)
    {
        var requested = pageIds.Distinct()
            .Select(id => RequestedPages.Of(id, found.TryGetValue(id, out var page), page, waitOver)).ToList();
        foreach (var page in requested.Where(p => p.Use == PageOutcome.Pinned))
            files[PageSnapshots.FileName(page.PageId)] = PageSnapshots.Write(found[page.PageId]!);
        files[RequestedPages.FileName] = RequestedPages.Write(RequestedPages.Merge(current, requested));
        return files;
    }
}
