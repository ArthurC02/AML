using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.CaseState;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Core.Shared;

namespace Aml.Services;

/// <summary>The PIN_CASE_PAGES job's payload: the Case, the ids of its pages still being read and when the Case asked for
/// them. Never a URL, a name or anything else of the customer.</summary>
public sealed record CasePagesJob(string CaseId, IReadOnlyList<string> PageIds, DateTimeOffset RequestedAt);

/// <summary>CasePages:* settings (external-sources.md#received-url-source-2); their bounds are every page-waiting job's
/// (<see cref="CasePageReanalysis.ValidateWaits"/>).</summary>
public sealed record CasePagesOptions
{
    /// <summary>How long after the Case asked for its pages the job waits for them (CasePages:MaxWaitMinutes); then it pins
    /// those settled, the others PAGE_NOT_SETTLED.</summary>
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>How long one attempt of the job waits for its pages to settle before it defers itself
    /// (CasePages:PageWaitSeconds), 30 s as the search's: a page's fetch and reading mostly end within it.</summary>
    public TimeSpan PageWait { get; init; } = TimeSpan.FromSeconds(30);

    /// <param name="batchTimeout">Batch:Timeout, the deadline of one attempt of the job.</param>
    public void Validate(TimeSpan batchTimeout) => CasePageReanalysis.ValidateWaits(MaxWait, PageWait, batchTimeout, "CasePages");
}

/// <summary>
/// A Case's URLs (pageUrls, external-sources.md#received-url-source-2), on the bank host in either mode: all URLs of a
/// request submitted kept in one call (<see cref="IReceivedPages.SubmitAsync"/>) and read as they stand, with no wait; each
/// page READ pinned in the Case's first revision, as pageIds pins one, and every page named in its input
/// (<see cref="RequestedPages"/>). The request never waits for a fetch: when some pages are still being read, the Case's
/// PIN_CASE_PAGES job reads them with a wait, defers itself while some are still pending and its overall wait is not over,
/// and then re-analyses the Case on its latest input with the settled pages pinned, as one new revision, through the routine
/// it shares with the grounding search's job (<see cref="CasePageReanalysis"/>).
/// </summary>
public sealed class CasePagesService(IJobStore jobs, ICaseStore cases, CaseService analyses, IReceivedPages pages,
    Func<IReadOnlyDictionary<string, string>, CaseInput> readCase, CasePagesOptions options, TimeProvider clock)
{
    public const string PinCasePages = "PIN_CASE_PAGES";

    /// <summary>One PIN_CASE_PAGES job a Case.</summary>
    public static string IdempotencyKey(string caseId) => $"{PinCasePages}:{caseId}";

    /// <summary>The pages of the URLs a Case's input names, by what they gave it (<see cref="PageUrlCounts"/>); null when it names none.</summary>
    public static PageUrlCounts? Counts(IReadOnlyDictionary<string, string> files) =>
        RequestedPages.In(files) is { Count: > 0 } requested ? PageUrlCounts.Of(requested) : null;

    /// <summary>
    /// The URLs of each Case of one request (one POST /api/cases, or every item of a batch), each list taken
    /// (<see cref="PageUrls.Taken"/>), all submitted kept in one call and read as they stand, with no wait: per Case, the files
    /// its input takes, each page READ as its snapshot (網頁_&lt;pageId&gt;.json) and every page in 網頁網址.json; none for a
    /// Case with no URL. Nothing of a Case reaches the pages' host.
    /// </summary>
    public async Task<IReadOnlyList<IReadOnlyDictionary<string, string>>> ReceiveAsync(IReadOnlyList<PageUrls> urls, CancellationToken ct)
    {
        var all = urls.SelectMany(u => u.Canonical).ToList();
        if (all.Count == 0) return [.. urls.Select(_ => new Dictionary<string, string>())];
        await pages.SubmitAsync(all, transient: false, ct).ConfigureAwait(false);
        var found = await CasePageReanalysis.SettleAsync(pages, all.Select(PageUrl.PageId), TimeSpan.Zero, ct).ConfigureAwait(false);
        return [.. urls.Select(u => u.Canonical.Count == 0 ? new Dictionary<string, string>()
            : Files(u.Canonical.Select(PageUrl.PageId), found, waitOver: false, new Dictionary<string, string>(StringComparer.Ordinal), null))];
    }

    /// <summary>Queues the Case's PIN_CASE_PAGES job when its input (<paramref name="files"/>; its latest stored input when null)
    /// names pages still being read, the job's payload their ids; one job a Case, so a request or batch job sent again queues none.</summary>
    public async Task QueueAsync(string caseId, IReadOnlyDictionary<string, string>? files, CancellationToken ct)
    {
        files ??= await cases.LatestInputAsync(caseId, ct).ConfigureAwait(false);
        var pending = RequestedPages.Pending(files is null ? [] : RequestedPages.In(files));
        if (pending.Count == 0) return;
        var now = clock.GetUtcNow();
        var job = new NewJob(Guid.CreateVersion7().ToString(), PinCasePages, Guid.CreateVersion7().ToString(), IdempotencyKey(caseId),
            JsonSerializer.Serialize(new CasePagesJob(caseId, pending, now), CaseJson.Options), caseId);
        await jobs.EnqueueAsync([job], now, ct).ConfigureAwait(false);
    }

    /// <summary>The Case's PIN_CASE_PAGES job as its row stands, with the batch it is queued under (the one
    /// POST /api/batches/{batchId}/rerun takes when it is DEAD_LETTER), or null when it has none.</summary>
    public async Task<PageReadingJob?> JobAsync(string caseId, CancellationToken ct) =>
        await jobs.GetByKeyAsync(IdempotencyKey(caseId), ct).ConfigureAwait(false) is { } row
            ? new PageReadingJob(row.Item.JobId, row.BatchId, EnumCodes.Code(row.Item.Status), row.Item.AnalysisRevision, row.Item.ErrorCode)
            : null;

    /// <summary>
    /// One attempt of a PIN_CASE_PAGES job: reads its pages, waiting up to <see cref="CasePagesOptions.PageWait"/> while the job
    /// is within <see cref="CasePagesOptions.MaxWait"/> of the Case's request, and throws <see cref="PagesPendingException"/>
    /// (CASE_PAGES_PENDING) while one is still PENDING then; past it, a page still PENDING is PAGE_NOT_SETTLED. Then the pages
    /// READ are pinned into the Case's latest input as received pages, its 網頁網址.json updated, and the Case re-analysed as
    /// one new revision; overtaken by another revision, the write is refused (<see cref="CaseInputSupersededException"/>) and
    /// the job runs again on the newer input. Returns the Case and the revision this attempt wrote, null when the input already
    /// held the pages as they are (the job run again after its revision).
    /// </summary>
    public async Task<(string CaseId, int? Revision)> RunAsync(CasePagesJob job, Func<Task> beforeWrite, bool lastAttempt, CancellationToken ct)
    {
        using var activity = AmlTelemetry.Source.StartActivity("PinCasePages");
        activity?.SetTag("aml.case_id", job.CaseId);
        var (basis, files) = await CasePageReanalysis.ReadCaseAsync(cases, job.CaseId, ct).ConfigureAwait(false);
        var waitOver = clock.GetUtcNow() >= job.RequestedAt + options.MaxWait;
        var found = await CasePageReanalysis.SettleAsync(pages, job.PageIds, waitOver ? TimeSpan.Zero : options.PageWait, ct).ConfigureAwait(false);
        if (!waitOver && job.PageIds.Any(id => !found.ContainsKey(id))) throw new PagesPendingException(BatchService.CasePagesPending);
        var updated = Files(job.PageIds.Distinct(StringComparer.Ordinal), found, waitOver: true, new Dictionary<string, string>(files),
            files.Any(f => RequestedPages.IsFile(f.Key)) ? RequestedPages.In(files) : null);
        return (job.CaseId, await CasePageReanalysis.ReanalyzeAsync(analyses, readCase, basis, files, updated, beforeWrite, lastAttempt, ct).ConfigureAwait(false));
    }

    // The pages of the ids as read (an id missing is still PENDING) into the files given: each page READ as its snapshot, and
    // 網頁網址.json with the pages of current, each of these in place of its entry.
    private static Dictionary<string, string> Files(IEnumerable<string> pageIds, Dictionary<string, PageRecord?> found, bool waitOver,
        Dictionary<string, string> files, IReadOnlyList<RequestedPage>? current)
    {
        var requested = pageIds.Distinct(StringComparer.Ordinal)
            .Select(id => RequestedPages.Of(id, found.TryGetValue(id, out var page), page, waitOver)).ToList();
        foreach (var page in requested.Where(p => p.Use == PageOutcome.Pinned))
            files[PageSnapshots.FileName(page.PageId)] = PageSnapshots.Write(found[page.PageId]!);
        files[RequestedPages.FileName] = RequestedPages.Write(RequestedPages.Merge(current, requested));
        return files;
    }
}
