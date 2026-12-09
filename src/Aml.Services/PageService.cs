using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Services.Ports;
using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;

namespace Aml.Services;

/// <summary>The FETCH_PAGE job's payload: the page and its canonical URL, never customer data.</summary>
public sealed record PageJob(string PageId, string Url);

/// <summary>A page a Case names that cannot be used: NOT_FOUND, or REFUSED / FAILED with the page's problem.</summary>
public sealed record UnusablePage(string PageId, string Status, string? Problem);

/// <summary>The snapshot files of the READ pages a Case names (name → content), and the pages that stop it.</summary>
public sealed record PinnedPages(IReadOnlyDictionary<string, string> Files, IReadOnlyList<UnusablePage> Unusable, IReadOnlyList<string> NotReady)
{
    /// <summary>The item's files and the snapshots of the pages it names, as stored with the Case.</summary>
    public IReadOnlyDictionary<string, string> Join(IReadOnlyDictionary<string, string> files, IEnumerable<string>? pageIds)
    {
        var pages = pageIds?.Distinct(StringComparer.Ordinal).Select(PageSnapshots.FileName)
            .Select(name => KeyValuePair.Create(name, Files[name])).ToList();
        return pages is not { Count: > 0 } ? files : files.Concat(pages).ToDictionary(f => f.Key, f => f.Value);
    }
}

/// <summary>The pinning of the pages a Case names, over whichever host keeps them (<see cref="IReceivedPages"/>).</summary>
public static class PagePinning
{
    private const string NotFound = "NOT_FOUND";

    /// <summary>
    /// The pages a Case names, each READ page as its snapshot file for the Case's input (the version the revision uses).
    /// A page unknown, REFUSED or FAILED is unusable; one still PENDING is not ready. Nothing of the Case reaches the page's host.
    /// </summary>
    public static async Task<PinnedPages> PinAsync(this IReceivedPages pages, IEnumerable<string> pageIds, CancellationToken ct)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var unusable = new List<UnusablePage>();
        var notReady = new List<string>();
        // Every distinct page read as stored, with no wait: an id not yielded is still PENDING. Nothing is pinned until the read
        // has ended whole; a read that fails throws, and pins nothing.
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        var read = new Dictionary<string, PageRecord?>(StringComparer.Ordinal);
        await foreach (var settled in pages.GetAllAsync(ids, TimeSpan.Zero, ct).ConfigureAwait(false)) read[settled.PageId] = settled.Page;
        foreach (var id in ids)
            switch (read.TryGetValue(id, out var stored) ? stored : null)
            {
                case null when !read.ContainsKey(id): notReady.Add(id); break;
                case null: unusable.Add(new(id, NotFound, null)); break;
                case { Status: PageStatus.Read } page: files[PageSnapshots.FileName(id)] = PageSnapshots.Write(page); break;
                case var page: unusable.Add(new(id, EnumCodes.Code(page.Status), page.Problem)); break;
            }
        return new(files, unusable, notReady);
    }
}

/// <summary>The receiving of the URLs of one request (the bank's POST /api/pages, the platform's readUrls), over whichever host keeps the pages.</summary>
public static class PageReceiving
{
    /// <summary>Each URL in the order given: the rule it breaks, or its page's receipt as <see cref="IReceivedPages.SubmitAsync"/>
    /// answers it, all of the request's valid URLs submitted in one call.</summary>
    public static async Task<IReadOnlyList<ReceivedUrl>> ReceiveAsync(this IReceivedPages pages, IReadOnlyList<string?> urls, bool transient, CancellationToken ct)
    {
        var read = urls.Select(PageUrl.Read).ToList();
        var submitted = new Queue<PageReceipt>(await pages.SubmitAsync([.. read.Where(r => r.Canonical is not null).Select(r => r.Canonical!)], transient, ct).ConfigureAwait(false));
        return [.. read.Select(r => r.Canonical is null ? new ReceivedUrl(null, r.Broken) : new ReceivedUrl(submitted.Dequeue(), null))];
    }
}

/// <summary>
/// Pages received by URL (external-sources.md#received-url-source-2), the in-process <see cref="IReceivedPages"/>: the
/// one-application bank host's, and the platform's behind readUrls, getDocument, getDocuments and releaseDocument: a page
/// reused (<see cref="Reused"/>) is returned as stored; otherwise a FETCH_PAGE job fetches and reads it, and judges it with the page judge when one is configured. The job retries a
/// transient problem and a missing stage or judgment answer while attempts are left; the last attempt stores the outcome
/// (FAILED, or the reading with the missing indicator).
/// </summary>
/// <param name="fetch">The page at a canonical URL as text, through the URL guard (Infra WebPages.ReadAsync).</param>
/// <param name="observeStageReader">As for <see cref="CaseService"/>: wraps each stage reader of one page's reading.</param>
/// <param name="observeStageCall">As for <see cref="CaseService"/>: wraps each awaited call of a reader read ahead.</param>
/// <param name="pageJudge">The page judgment's model (external-sources.md#page-judgment); without it a page is not judged.</param>
/// <param name="observeJudgment">Told each page's judgment (the host logs it).</param>
public sealed class PageService(IPageStore store, Func<Uri, CancellationToken, Task<PageFetch>> fetch, TimeProvider clock,
    INewsModel? newsModel = null, IEnumerable<IStageReader>? stageReaders = null, StageReaderObserver? observeStageReader = null,
    StageCallObserver? observeStageCall = null, IPageJudge? pageJudge = null, PageJudgmentObserver? observeJudgment = null) : IReceivedPages
{
    public const string FetchPage = "FETCH_PAGE";

    /// <summary>How long a stored outcome other than a kept page's READ (REFUSED, FAILED, and a transient page's READ) is reused,
    /// and the one-day bound of a transient page; the job key holds the date, so a page is fetched at most once a day.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    private readonly IStageReader[] stageModels = [.. stageReaders ?? []];

    /// <summary>Each page's receipt as stored when its outcome is reused (<see cref="Reused"/>); else queued, or already queued
    /// today, for a fetch, PENDING. Two transactions at most, whatever the number of URLs: the receipts read (with the one-day
    /// bound, which runs with the submits and releases, no timer of its own), then the fetches queued when any is needed.</summary>
    public async Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct)
    {
        if (canonicalUrls.Count == 0) return [];
        var now = clock.GetUtcNow();
        var pageIds = canonicalUrls.Select(PageUrl.PageId).ToList();
        var urls = canonicalUrls.Zip(pageIds).DistinctBy(u => u.Second, StringComparer.Ordinal).ToList();
        var stored = (await store.SubmittedAsync([.. urls.Select(u => u.Second)], transient, now - MaxAge, ct).ConfigureAwait(false))
            .ToDictionary(s => s.Page.PageId, StringComparer.Ordinal);
        // Keyed by page id, never by URL: a lookup that misses names no URL.
        var answers = new Dictionary<string, PageReceipt>(StringComparer.Ordinal);
        var fetches = new List<(PageReceipt, NewJob)>();
        var day = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var (url, pageId) in urls)
        {
            if (stored.TryGetValue(pageId, out var page) && Reused(page, now)) { answers[pageId] = page.Page; continue; }
            var job = new NewJob(Guid.CreateVersion7().ToString(), FetchPage, Guid.CreateVersion7().ToString(), $"{FetchPage}:{pageId}:{day}",
                JsonSerializer.Serialize(new PageJob(pageId, url), CaseJson.Options));
            fetches.Add((new PageReceipt(pageId, url, PageStatus.Pending, now), job));
        }
        // The day's job may have been queued and run since the read above: the store then returns the page as that job left it.
        if (fetches.Count > 0)
            foreach (var page in await store.QueueAsync(fetches, transient, ct).ConfigureAwait(false)) answers[page.PageId] = page;
        return [.. pageIds.Select(id => answers[id])];
    }

    /// <summary>Whether a stored page is answered as it is: a kept page READ whatever its age (a published article rarely
    /// changes, and its reading names the versions that made it: decisions.md, sources and list types); any other outcome, and a
    /// transient page's, when fetched within <see cref="MaxAge"/>. A PENDING page is queued (today's job, or a new one).</summary>
    private static bool Reused(StoredPage stored, DateTimeOffset now) =>
        stored.Page is { Status: not PageStatus.Pending, FetchedAt: { } at } page && ((stored.Kept && page.Status == PageStatus.Read) || now - at < MaxAge);

    /// <summary>Removes the transient pages named (not a kept one, nor one still PENDING), and with them every transient page
    /// past the one-day bound.</summary>
    public Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct) =>
        store.ReleaseAsync([.. pageIds.Where(PageUrl.IsPageId)], clock.GetUtcNow() - MaxAge, ct);

    /// <summary>The page, or null: an id that is not a page id's shape (<see cref="PageUrl.IsPageId"/>) names no page, whatever is stored.</summary>
    public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) =>
        PageUrl.IsPageId(pageId) ? store.GetAsync(pageId, ct) : Task.FromResult<PageRecord?>(null);

    /// <summary>The most pages one store read holds: what bounds the memory of a many-page read, whatever its number of ids
    /// (a page's text is at most 5,242,880 characters).</summary>
    public const int PagesPerRead = 20;

    /// <summary>How often a many-page read with a wait asks the store for the receipts of the pages still PENDING.</summary>
    public static readonly TimeSpan SettlePoll = TimeSpan.FromSeconds(1);

    /// <summary>The pages as they settle (<see cref="IReceivedPages.GetAllAsync"/>): the distinct ids read <see cref="PagesPerRead"/>
    /// at a time, each settled page and each id no page has yielded in the order given (an id that is not a page id's shape names
    /// no page); then, until <paramref name="wait"/> has passed, the receipts of the pages still PENDING read every
    /// <see cref="SettlePoll"/>, and each page no longer PENDING read and yielded (a page gone since, released or past the
    /// one-day bound, as null). Nothing here starts or stops a fetch: a reader that goes away leaves every fetch to its job.</summary>
    public async IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        IReceivedPages.CheckWaited(ids.Count, wait);
        var until = clock.GetUtcNow() + wait;
        var pending = new List<string>();
        await foreach (var settled in SettledAsync(ids, pending, ct).ConfigureAwait(false)) yield return settled;
        while (pending.Count > 0 && clock.GetUtcNow() < until)
        {
            var left = until - clock.GetUtcNow();
            await Task.Delay(left < SettlePoll ? left : SettlePoll, clock, ct).ConfigureAwait(false);
            var still = (await store.GetReceiptsAsync(pending, ct).ConfigureAwait(false))
                .Where(r => r.Status == PageStatus.Pending).Select(r => r.PageId).ToHashSet(StringComparer.Ordinal);
            var moved = pending.Where(id => !still.Contains(id)).ToList();
            pending.RemoveAll(id => !still.Contains(id));
            // A page queued again between its receipt and its read is PENDING again: back to waiting.
            await foreach (var settled in SettledAsync(moved, pending, ct).ConfigureAwait(false)) yield return settled;
        }
    }

    // The pages of these ids, one store read of at most PagesPerRead after another, each read's pages yielded before the next
    // read; a page PENDING is added to pending instead.
    private async IAsyncEnumerable<SettledPage> SettledAsync(List<string> ids, List<string> pending,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var chunk in ids.Chunk(PagesPerRead))
            foreach (var settled in await ReadSettledAsync(chunk, pending, ct).ConfigureAwait(false)) yield return settled;
    }

    // One store read of at most PagesPerRead ids: the pages settled and the ids no page has, in the order given; a page PENDING
    // is added to pending instead.
    private async Task<List<SettledPage>> ReadSettledAsync(string[] ids, List<string> pending, CancellationToken ct)
    {
        var shaped = ids.Where(PageUrl.IsPageId).ToList();
        var found = (shaped.Count == 0 ? [] : await store.GetAllAsync(shaped, ct).ConfigureAwait(false)).ToDictionary(p => p.PageId, StringComparer.Ordinal);
        var settled = new List<SettledPage>(ids.Length);
        foreach (var id in ids)
            if (found.GetValueOrDefault(id) is { Status: PageStatus.Pending }) pending.Add(id);
            else settled.Add(new(id, PageUrl.IsPageId(id) ? found.GetValueOrDefault(id) : null));
        return settled;
    }

    /// <summary>Runs one FETCH_PAGE job: fetch, read, store. Throws <see cref="PageFetchRetryException"/> or
    /// <see cref="StageAnswerMissingException"/> to be retried, unless this is the last attempt.</summary>
    /// <param name="deadline">When the job's deadline falls (its <paramref name="ct"/> is cancelled then): every judgment call
    /// ends <see cref="JudgmentMargin"/> before it, and none starts with less than <see cref="BudgetedStageReader.MinCall"/>
    /// left after the margin. Null: no deadline.</param>
    public async Task FetchAsync(PageJob job, string jobId, bool lastAttempt, Func<Task> beforeWrite, CancellationToken ct, DateTimeOffset? deadline = null)
    {
        var fetched = await fetch(new Uri(job.Url), ct).ConfigureAwait(false);
        if (fetched.Transient && !lastAttempt) throw new PageFetchRetryException(fetched.Problem!);
        var fetchedAt = clock.GetUtcNow();
        var published = PageReadings.Published(fetched, fetchedAt);
        var reading = await ReadPageAsync(job, fetched, fetchedAt, published, lastAttempt, deadline, ct).ConfigureAwait(false);
        await StoreOutcomeAsync(job, jobId, fetched, fetchedAt, published, reading, beforeWrite, ct).ConfigureAwait(false);
    }

    /// <summary>The time a judgment call leaves before the job's deadline, for the page and its UNANSWERED judgment to be stored
    /// on a last attempt rather than the job dying on TIMEOUT mid-call.</summary>
    public static readonly TimeSpan JudgmentMargin = TimeSpan.FromSeconds(5);

    // One page's judgment: each piece asked with what is left before the deadline less the margin (the judge's own per-call
    // timeout bounds it too); with less than MinCall of that the judge is not asked and the page is UNANSWERED. A cancelled
    // job stops the calls.
    private async Task<PageJudgment> JudgeAsync(IPageJudge judge, string pageId, string text, DateTimeOffset? deadline, CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var asked = 0;
        var judgment = await PageJudgments.JudgeAsync(text, piece =>
        {
            ct.ThrowIfCancellationRequested();
            var left = deadline is { } due ? due - clock.GetUtcNow() - JudgmentMargin : Timeout.InfiniteTimeSpan;
            if (deadline is not null && left < BudgetedStageReader.MinCall) return Task.FromResult<PageJudgeAnswer?>(null);
            asked++;
            return judge.JudgeAsync(piece, left, ct);
        }, judge.Version).ConfigureAwait(false);
        AmlTelemetry.PageJudgmentCalls.Add(1, new KeyValuePair<string, object?>("outcome", EnumCodes.Code(judgment.Status)));
        observeJudgment?.Invoke(pageId, asked, judgment, clock.GetElapsedTime(started));
        return judgment;
    }

    private async Task<PageReading?> ReadPageAsync(PageJob job, PageFetch fetched, DateTimeOffset fetchedAt, (PartialDate? On, PublicationSource Source) published,
        bool lastAttempt, DateTimeOffset? deadline, CancellationToken ct)
    {
        // A page with no text (refused, failed) is not read.
        if (fetched.Text is not { } text) return null;
        // Relative dates resolve against the report date, as when a Case reads the page (PageCandidates.News): an update
        // date is no report date. Without one, the fetch date bounds a written year.
        var reportDate = published.Source == PublicationSource.UpdateDate ? null : published.On;
        var fetchedOn = DateOnly.FromDateTime(fetchedAt.UtcDateTime);
        // Read ahead as for one analysis of a Case; the recording pass and the real one share the news models' results.
        var model = NewsModelMemo.ForReading(newsModel, stageModels, asksModels: true);
        var readers = await StageReadAhead.ReadersAsync(stageModels, asksModels: true,
            r => PageReadings.Read(job.PageId, text, model, r, fetched.TableRows, reportDate, fetchedOn),
            clock, observeStageReader, observeStageCall, ct).ConfigureAwait(false);
        var reading = PageReadings.Read(job.PageId, text, model, readers, fetched.TableRows, reportDate, fetchedOn);
        if (!lastAttempt && PageReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
        // Judged from the text alone; the persons above are read whatever it says. A missing answer is retried as a stage one is.
        if (pageJudge is not null)
        {
            var judgment = await JudgeAsync(pageJudge, job.PageId, text, deadline, ct).ConfigureAwait(false);
            if (!lastAttempt && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
            reading = reading with { Judgment = judgment };
        }
        return reading;
    }

    private async Task StoreOutcomeAsync(PageJob job, string jobId, PageFetch fetched, DateTimeOffset fetchedAt, (PartialDate? On, PublicationSource Source) published,
        PageReading? reading, Func<Task> beforeWrite, CancellationToken ct)
    {
        var stored = await store.GetAsync(job.PageId, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Page {job.PageId} is not stored");
        var (publishedOn, publishedFrom) = published;
        var outcome = stored with
        {
            JobId = jobId,
            Status = reading is not null ? PageStatus.Read : fetched.Transient ? PageStatus.Failed : PageStatus.Refused,
            Problem = fetched.Problem,
            FinalUrl = fetched.FinalUrl,
            MediaType = fetched.MediaType,
            Title = fetched.Title,
            FetchedAt = fetchedAt,
            ContentHash = fetched.ContentHash,
            PublishedOn = reading is null ? null : publishedOn,
            PublishedOnSource = reading is null ? null : publishedFrom,
            Text = fetched.Text,
            Persons = reading?.Persons,
            OtherEvents = reading?.OtherEvents,
            Model = reading?.Model,
            Judgment = reading?.Judgment,
        };
        ct.ThrowIfCancellationRequested();
        await beforeWrite().ConfigureAwait(false);
        // False: the page was queued again under another job since; that job stores its own outcome.
        await store.SaveAsync(outcome, ct).ConfigureAwait(false);
    }
}

/// <summary>A transient page problem (5xx, 429, robots.txt unavailable, unreachable) with attempts left; the message is the problem code, the job's error code.</summary>
public sealed class PageFetchRetryException : Exception
{
    public PageFetchRetryException() : base(PageProblems.Unreachable) { }

    public PageFetchRetryException(string problem) : base(problem) { }

    public PageFetchRetryException(string message, Exception inner) : base(message, inner) { }
}
