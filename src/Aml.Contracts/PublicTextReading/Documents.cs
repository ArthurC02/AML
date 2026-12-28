using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Contracts.PublicTextReading;

public sealed record ReadUrlsRequest([property: Required, MinLength(1), MaxLength(ReadUrlsRequest.MaxUrls)] IReadOnlyList<string?>? Urls,
    [property: Range(0, GetDocumentsRequest.MaxWaitSeconds)] int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxUrls = 500;
}

public sealed record ReadUrlsResponse(IReadOnlyList<ReceivedUrl> Documents);

public sealed record GetDocumentsRequest([property: Required, MinLength(1), MaxLength(GetDocumentsRequest.MaxDocumentIds)] IReadOnlyList<string?>? DocumentIds,
    [property: Range(0, GetDocumentsRequest.MaxWaitSeconds)] int? WaitSeconds = null, bool? IncludeText = null)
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

public sealed record LinesWaiting(IReadOnlyList<string> Waiting);

public sealed record LinesEnd(bool End, bool Complete, IReadOnlyList<string> Pending)
{
    public static LinesEnd Of(IReadOnlyList<string> pending) => new(true, pending.Count == 0, pending);
}
