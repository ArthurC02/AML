using System.Text.Json.Serialization;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Contracts.PublicTextReading;

/// <summary>IncludeText, here and below: absent or false, a page comes without its text, which is untrusted.</summary>
public sealed record ReadUrlsRequest(IReadOnlyList<string?>? Urls, int? WaitSeconds = null, bool? IncludeText = null)
{
    /// <summary>A public figure's news by the hundred in one request or two.</summary>
    public const int MaxUrls = 500;
}

public sealed record ReadUrlsResponse(int SchemaVersion, IReadOnlyList<ReceivedUrl> Pages);

public sealed record GetDocumentsRequest(IReadOnlyList<string?>? PageIds, int? WaitSeconds = null, bool? IncludeText = null)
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

    public static DocumentResponse Of(PageRecord page) => new(CurrentSchemaVersion, page);
}

/// <summary>PageId is the text asked for, so an id that is no page id is answered as asked.</summary>
public sealed record DocumentLine(int SchemaVersion, string PageId,
    [property: JsonRequired]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] PageRecord? Document)
{
    public static DocumentLine Of(SettledPage page) =>
        new(DocumentResponse.CurrentSchemaVersion, page.PageId.ToString(), page.Page);

    public static DocumentLine NoPage(string asked) => new(DocumentResponse.CurrentSchemaVersion, asked, null);
}

public sealed record DocumentsWaiting(int SchemaVersion, IReadOnlyList<string> Waiting);

public sealed record DocumentsEnd(int SchemaVersion, bool End, bool Complete, IReadOnlyList<string> Pending)
{
    public static DocumentsEnd Of(IReadOnlyList<string> pending) => new(DocumentResponse.CurrentSchemaVersion, true, pending.Count == 0, pending);
}
