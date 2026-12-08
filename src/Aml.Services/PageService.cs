using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Pages;
using Aml.Core.Ports;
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
        // Every distinct page read as one operation: from the platform, one call a page under one overall bound (PlatformDocuments).
        var ids = pageIds.Distinct(StringComparer.Ordinal).ToList();
        var read = await pages.GetAllAsync(ids, ct).ConfigureAwait(false);
        // One answer per page asked, in order, each that page or none: anything else is a defect of the pages' host, refused
        // whole as any answer that is not the contract's (platform-contract.md#operations), never pinned in part.
        if (read.Count != ids.Count) throw new InvalidDataException("The page host answered for another number of pages than asked.");
        if (ids.Zip(read).Any(x => x.Second is { } page && page.PageId != x.First))
            throw new InvalidDataException("The page host answered with another page than the one asked for.");
        foreach (var (id, stored) in ids.Zip(read))
            switch (stored)
            {
                case null: unusable.Add(new(id, NotFound, null)); break;
                case { Status: PageStatus.Pending }: notReady.Add(id); break;
                case { Status: PageStatus.Read } page: files[PageSnapshots.FileName(id)] = PageSnapshots.Write(page); break;
                case var page: unusable.Add(new(id, EnumCodes.Code(page.Status), page.Problem)); break;
            }
        return new(files, unusable, notReady);
    }
}

/// <summary>
/// Pages received by URL (external-sources.md#received-url-source-2), the in-process <see cref="IReceivedPages"/>: the
/// one-application bank host's, and the platform's behind readUrl and getDocument: a page read within <see cref="MaxAge"/> is returned
/// as stored; otherwise a FETCH_PAGE job fetches and reads it, and judges it with the page judge when one is configured. The job retries a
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

    /// <summary>How long a stored outcome (READ, REFUSED or FAILED) is reused; the job key holds the date, so a page is fetched at most once a day.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(1);

    private readonly IStageReader[] stageModels = [.. stageReaders ?? []];

    /// <summary>The page as stored when its outcome is fresh (Queued false); else the page queued, or already queued today, for a
    /// fetch (Queued true while it is PENDING).</summary>
    public async Task<(PageRecord Page, bool Queued)> SubmitAsync(string canonicalUrl, CancellationToken ct)
    {
        var pageId = PageUrl.PageId(canonicalUrl);
        var now = clock.GetUtcNow();
        var stored = await store.GetAsync(pageId, ct).ConfigureAwait(false);
        if (stored is { Status: not PageStatus.Pending, FetchedAt: { } at } && now - at < MaxAge) return (stored, false);
        var day = now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var job = new NewJob(Guid.CreateVersion7().ToString(), FetchPage, Guid.CreateVersion7().ToString(), $"{FetchPage}:{pageId}:{day}",
            JsonSerializer.Serialize(new PageJob(pageId, canonicalUrl), CaseJson.Options));
        // The day's job may have been queued and run since the read above: the store then returns the page as that job left it,
        // and a page no longer PENDING is answered as stored, not as queued.
        var page = await store.QueueAsync(new PageRecord(pageId, canonicalUrl, PageStatus.Pending, now, job.JobId, job.BatchId), job, ct).ConfigureAwait(false);
        return (page, page.Status == PageStatus.Pending);
    }

    /// <summary>The page, or null: an id that is not a page id's shape (<see cref="PageUrl.IsPageId"/>) names no page, whatever is stored.</summary>
    public Task<PageRecord?> GetAsync(string pageId, CancellationToken ct) =>
        PageUrl.IsPageId(pageId) ? store.GetAsync(pageId, ct) : Task.FromResult<PageRecord?>(null);

    public async Task<IReadOnlyList<PageRecord?>> GetAllAsync(IReadOnlyList<string> pageIds, CancellationToken ct)
    {
        var pages = new List<PageRecord?>(pageIds.Count);
        foreach (var id in pageIds) pages.Add(await GetAsync(id, ct).ConfigureAwait(false));
        return pages;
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
        PageReading? reading = null;
        if (fetched.Text is { } text)
        {
            // Relative dates resolve against the report date, as when a Case reads the page (PageCandidates.News): an update
            // date is no report date. Without one, the fetch date bounds a written year.
            var reportDate = published.Source == PublicationSource.UpdateDate ? null : published.On;
            var fetchedOn = DateOnly.FromDateTime(fetchedAt.UtcDateTime);
            // Read ahead as for one analysis of a Case; the recording pass and the real one share the news models' results.
            var model = NewsModelMemo.ForReading(newsModel, stageModels, asksModels: true);
            var readers = await StageReadAhead.ReadersAsync(stageModels, asksModels: true,
                r => PageReadings.Read(job.PageId, text, model, r, fetched.TableRows, reportDate, fetchedOn),
                clock, observeStageReader, observeStageCall, ct).ConfigureAwait(false);
            reading = PageReadings.Read(job.PageId, text, model, readers, fetched.TableRows, reportDate, fetchedOn);
            if (!lastAttempt && PageReadings.StageAnswerMissing(reading)) throw new StageAnswerMissingException();
            // Judged from the text alone; the persons above are read whatever it says. A missing answer is retried as a stage one is.
            if (pageJudge is not null)
            {
                var judgment = await JudgeAsync(pageJudge, job.PageId, text, deadline, ct).ConfigureAwait(false);
                if (!lastAttempt && judgment.Status == PageJudgmentStatus.Unanswered) throw new StageAnswerMissingException();
                reading = reading with { Judgment = judgment };
            }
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
