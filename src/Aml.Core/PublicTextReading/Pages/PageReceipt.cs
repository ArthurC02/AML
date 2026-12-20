using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Pages;

/// <summary>Never the page's text, persons or reading, so a request of many URLs answers a bounded size.</summary>
public sealed record PageReceipt(PageId PageId, string Url, PageStatus Status, DateTimeOffset RequestedAt, string? Problem = null, DateTimeOffset? FetchedAt = null);

/// <summary>Rule: the one of <see cref="PageUrl.Read"/> the URL breaks (never the URL).</summary>
public sealed record ReceivedUrl(PageReceipt? Receipt = null, string? Rule = null);
