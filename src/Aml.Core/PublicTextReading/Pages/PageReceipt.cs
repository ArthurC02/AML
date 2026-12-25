using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Pages;

public sealed record PageReceipt(PageId PageId, string Url, PageStatus Status, DateTimeOffset RequestedAt, string? Problem = null, DateTimeOffset? FetchedAt = null);

public sealed record ReceivedUrl(PageReceipt? Receipt = null, string? Rule = null);
