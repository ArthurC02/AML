using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Contracts.PublicTextReading;

public sealed record ReadUrlsRequest(IReadOnlyList<string?>? Urls, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxUrls = 500;
}

public sealed record ReadUrlsResponse(int SchemaVersion, IReadOnlyList<ReceivedUrl> Documents);

public sealed record GetDocumentsRequest(IReadOnlyList<string?>? DocumentIds, int? WaitSeconds = null, bool? IncludeText = null)
{
    public const int MaxDocumentIds = 500;

    public const int MaxWaitSeconds = 300;

    public const string MediaType = "application/x-ndjson";

    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);
}

public sealed record DocumentResponse(int SchemaVersion, DocumentRecord Document)
{
    public const int CurrentSchemaVersion = 2;

    public static DocumentResponse Of(DocumentRecord document) => new(CurrentSchemaVersion, document);
}

public sealed record DocumentLine(int SchemaVersion, string DocumentId,
    [property: JsonRequired]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] DocumentRecord? Document)
{
    public static DocumentLine Of(SettledDocument document) =>
        new(DocumentResponse.CurrentSchemaVersion, document.DocumentId.ToString(), document.Record);

    public static DocumentLine NoDocument(string asked) => new(DocumentResponse.CurrentSchemaVersion, asked, null);
}

public sealed record DocumentsWaiting(int SchemaVersion, IReadOnlyList<string> Waiting);

public sealed record DocumentsEnd(int SchemaVersion, bool End, bool Complete, IReadOnlyList<string> Pending)
{
    public static DocumentsEnd Of(IReadOnlyList<string> pending) => new(DocumentResponse.CurrentSchemaVersion, true, pending.Count == 0, pending);
}
