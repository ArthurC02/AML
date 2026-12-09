namespace Aml.Core.Pages;

/// <summary>
/// Where the bank side takes received pages (external-sources.md#received-url-source-2, platform-contract.md), a URL received
/// and a page the grounding search kept alike: canonical URLs submitted, pages asked for by their ids. Without Platform:Url the
/// bank host fetches and reads the page itself (Services.PageService); with it the platform does, and the bank only asks
/// (Infra.Platform.PlatformDocuments).
/// It lives with the page records it answers, as <c>Screening.INewsStageReadings</c> lives with the readings, not with the
/// storage ports of Aml.Services: it is no store of the bank's, but the source of a page, whichever host keeps it.
/// </summary>
public interface IReceivedPages
{
    /// <summary>The receipts of the pages of the canonical URLs of one request, one per URL in the order given (the same URL
    /// twice is one page, answered at both places): each page as stored when its outcome is reused (platform-contract.md,
    /// reuse); else the page queued, or already queued today, for a fetch, PENDING. A page is PENDING exactly when it waits on
    /// a fetch; an empty list asks nothing. The pages themselves are asked for by their ids (<see cref="GetAllAsync"/>).
    /// <paramref name="transient"/>: pages the grounding search kept, held only until <see cref="ReleaseAsync"/>, else the
    /// one-day bound (platform-contract.md, transient pages); received URLs are false (kept), and a kept submit of the same
    /// page, before or after, keeps it.</summary>
    Task<IReadOnlyList<PageReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, bool transient, CancellationToken ct);

    /// <summary>Releases the pages submitted as transient once the bank has taken them: each is removed unless it is kept or
    /// still PENDING (the one-day bound removes those left). An unknown id is no error.</summary>
    Task ReleaseAsync(IReadOnlyList<string> pageIds, CancellationToken ct);

    /// <summary>The page, or null when no page has that id.</summary>
    Task<PageRecord?> GetAsync(string pageId, CancellationToken ct);

    /// <summary>
    /// The pages of the ids of one request as they settle (platform-contract.md, getDocuments), each distinct id yielded at most
    /// once: first every page already settled (READ, REFUSED, FAILED) and every id no page has (null; also an id that is not a
    /// page id's shape), read in bounded chunks; then, while <paramref name="wait"/> has not passed, each page that settles
    /// meanwhile. The enumeration ends when every id is yielded or the wait is over: the ids never yielded are the pages still
    /// PENDING. A wait of zero yields what is stored and ends, for any number of ids; a wait above zero is asked for at most
    /// <see cref="MaxWaitedPageIds"/> distinct ids (more is the caller's <see cref="ArgumentException"/>, on either host,
    /// <see cref="CheckWaited"/>). The one way pages are read in number.
    /// <para>A failure ends the enumeration with its exception (where the pages are remote, <c>PlatformUnavailableException</c>
    /// for any failure of the read; the caller's own cancellation as itself). The pages yielded before it were valid, but the
    /// set is not whole: an id not yielded may not be read as pending. A caller that acts on the set (the pinning of a Case's
    /// pages, the search job's settling) acts only once the enumeration has ended without one.</para>
    /// </summary>
    IAsyncEnumerable<SettledPage> GetAllAsync(IReadOnlyList<string> pageIds, TimeSpan wait, CancellationToken ct);

    /// <summary>The most distinct ids one read with a wait takes: one getDocuments request's (platform-contract.md), as the
    /// wait is one request's.</summary>
    public const int MaxWaitedPageIds = 500;

    /// <summary>Refuses what <see cref="GetAllAsync"/> does not take: a wait above zero for more than
    /// <see cref="MaxWaitedPageIds"/> distinct ids.</summary>
    public static void CheckWaited(int distinctIds, TimeSpan wait)
    {
        if (wait > TimeSpan.Zero && distinctIds > MaxWaitedPageIds)
            throw new ArgumentException($"A wait is asked for at most {MaxWaitedPageIds} page ids.", nameof(distinctIds));
    }
}

/// <summary>One page of a many-page read (<see cref="IReceivedPages.GetAllAsync"/>) as it settled: the id asked for, and its
/// page (READ, REFUSED or FAILED), or null when no page has the id.</summary>
public sealed record SettledPage(string PageId, PageRecord? Page);
