using System.Text.Json.Serialization;
using Aml.Core.Pages;

namespace Aml.Contracts;

public sealed record ReadUrlsRequest(IReadOnlyList<string?>? Urls, bool? Transient = null)
{
    /// <summary>A public figure's news by the hundred in one request or two.</summary>
    public const int MaxUrls = 500;
}

public sealed record ReadUrlsResponse(int SchemaVersion, IReadOnlyList<ReceivedUrl> Pages);

public sealed record GetDocumentsRequest(IReadOnlyList<string?>? PageIds, int? WaitSeconds = null)
{
    /// <summary>The answer is a stream of one page a line, so this bounds no memory.</summary>
    public const int MaxPageIds = 500;

    public const int MaxWaitSeconds = 300;

    public const string MediaType = "application/x-ndjson";

    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);
}

public sealed record DocumentResponse(int SchemaVersion, PageRecord Document)
{
    /// <summary>Of every documents answer and line; any other is refused, not half-read.</summary>
    public const int CurrentSchemaVersion = 2;

    public static DocumentResponse Of(PageRecord page) => new(CurrentSchemaVersion, Bare(page));

    // Its job ids mean nothing to the bank's job table.
    internal static PageRecord Bare(PageRecord page) => page with { JobId = null, BatchId = null };
}

public sealed record DocumentLine(int SchemaVersion, string PageId,
    [property: JsonRequired]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PageRecord? Document)
{
    public static DocumentLine Of(SettledPage page) =>
        new(DocumentResponse.CurrentSchemaVersion, page.PageId, page.Page is { } stored ? DocumentResponse.Bare(stored) : null);
}

public sealed record DocumentsWaiting(int SchemaVersion, IReadOnlyList<string> Waiting);

public sealed record DocumentsEnd(int SchemaVersion, bool Complete, IReadOnlyList<string> Pending);
