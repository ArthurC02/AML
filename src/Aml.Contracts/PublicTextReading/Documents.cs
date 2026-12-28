using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Contracts.PublicTextReading;

public sealed record ReadUrlsRequest(IReadOnlyList<string?>? Urls, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxUrls = 500;
}

public sealed record ReadUrlsResponse(IReadOnlyList<ReceivedUrl> Documents);

public sealed record GetDocumentsRequest(IReadOnlyList<string?>? DocumentIds, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxDocumentIds = 500;

    public const int MaxWaitSeconds = 300;

    public const string MediaType = "application/x-ndjson";

    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);
}

public sealed record DocumentResponse(DocumentRecord Document);

public sealed record DocumentLine(string DocumentId,
    [property: JsonRequired]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DocumentRecord? Document);

public sealed record DocumentsWaiting(IReadOnlyList<string> Waiting);

public sealed record DocumentsEnd(bool End, bool Complete, IReadOnlyList<string> Pending)
{
    public static DocumentsEnd Of(IReadOnlyList<string> pending) => new(true, pending.Count == 0, pending);
}
