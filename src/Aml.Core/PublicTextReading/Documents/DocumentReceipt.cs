using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Documents;

public sealed record DocumentReceipt(DocumentId DocumentId, string Url, DocumentStatus Status, DateTimeOffset RequestedAt, string? Problem = null, DateTimeOffset? FetchedAt = null);

public sealed record ReceivedUrl(DocumentReceipt? Receipt = null, string? Rule = null);
