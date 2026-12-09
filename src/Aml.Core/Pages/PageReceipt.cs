namespace Aml.Core.Pages;

/// <summary>
/// What a submit answers of a page (platform-contract.md, readUrls): its id, canonical URL, status, the problem of a page not
/// read, and when it was requested and fetched; never its text, persons or reading, so a request of many URLs answers a
/// bounded size. A caller that needs the page asks for it by its id.
/// </summary>
public sealed record PageReceipt(string PageId, string Url, PageStatus Status, DateTimeOffset RequestedAt, string? Problem = null, DateTimeOffset? FetchedAt = null);

/// <summary>One URL of a request as answered: its page's receipt, or the rule of <see cref="PageUrl.Read"/> it breaks (never the URL).</summary>
public sealed record ReceivedUrl(PageReceipt? Receipt = null, string? Rule = null);
