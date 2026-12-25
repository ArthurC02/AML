using Aml.Contracts.PublicTextReading;
using Aml.Contracts.Search;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Platform.PublicTextReading;

/// <summary>The status and headers sent at once, then the head line where the operation has one, then the pages' lines
/// (<see cref="DocumentLines"/>). Holds no rule.</summary>
internal sealed class DocumentStream(IReadOnlyList<string> pageIds, IAsyncEnumerable<SettledPage> pages, TimeProvider clock, Func<Stream, CancellationToken, Task>? head = null)
    : IResult, Microsoft.AspNetCore.Http.Metadata.IEndpointMetadataProvider
{
    /// <summary>What an operation has submitted, under its own first line: that line is the caller's to resume by, should the rest be cut off.</summary>
    public static DocumentStream Under<T>(T head, IEnumerable<PageId> submitted, PageReceiver pages, TimeProvider clock, int? waitSeconds, bool? includeText, CancellationToken ct)
    {
        List<PageId> ids = [.. submitted.Distinct()];
        return new DocumentStream([.. ids.Select(id => id.ToString())], Pages(pages, ids, waitSeconds, includeText, ct), clock, (body, stop) => DocumentLines.LineAsync(body, head, stop));
    }

    public static IAsyncEnumerable<SettledPage> Pages(PageReceiver pages, IReadOnlyList<PageId> ids, int? waitSeconds, bool? includeText, CancellationToken ct) =>
        pages.GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds ?? 0), ct).Select(settled => includeText == true ? settled : settled with { Page = Evidence(settled.Page) });

    /// <summary>A page without its text: who asked for no text is handed nothing untrusted but the quotes the evidence rests on.</summary>
    public static PageRecord? Evidence(PageRecord? page) => page is null ? null : page with { Text = null };

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var headAlone = head is not null && HeadAlone(httpContext.Request);
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = headAlone ? Json : GetDocumentsRequest.MediaType;
        await httpContext.Response.StartAsync(httpContext.RequestAborted);
        if (head is not null) await head(httpContext.Response.Body, httpContext.RequestAborted);
        if (!headAlone) await DocumentLines.WriteAsync(httpContext.Response.Body, pageIds, pages, clock, httpContext.RequestAborted);
    }

    private const string Json = "application/json";

    // Said by the request, since a caller that hangs up after the head line is seen gone only once pages were read for it, or, behind
    // a proxy, not at all.
    private static bool HeadAlone(HttpRequest request) =>
        request.GetTypedHeaders().Accept is { Count: > 0 } accepted && accepted.All(a => a.MediaType.Equals(Json, StringComparison.OrdinalIgnoreCase));

    // The media type; its schema, one of the line shapes, is set by AddDocumentLinesSchema.
    public static void PopulateMetadata(System.Reflection.MethodInfo method, EndpointBuilder builder) =>
        builder.Metadata.Add(new Microsoft.AspNetCore.Http.ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(DocumentLine), [GetDocumentsRequest.MediaType]));

    private static readonly Type[] PageLines = [typeof(DocumentLine), typeof(DocumentsWaiting), typeof(DocumentsEnd)];

    private static readonly Dictionary<string, Type[]> Lines = new(StringComparer.Ordinal)
    {
        ["getDocuments"] = PageLines,
        ["readUrls"] = [typeof(ReadUrlsResponse), .. PageLines],
        ["searchWeb"] = [typeof(SearchWebResponse), .. PageLines],
    };

    public static void AddDocumentLinesSchema(IServiceCollection services) =>
        services.Configure<Microsoft.AspNetCore.OpenApi.OpenApiOptions>("v1", o => o.AddOperationTransformer(async (operation, context, ct) =>
        {
            if (!Lines.TryGetValue(operation.OperationId ?? "", out var lines) || operation.Responses is null || !operation.Responses.TryGetValue("200", out var answer)
                || answer.Content is null || !answer.Content.TryGetValue(GetDocumentsRequest.MediaType, out var media))
                return;
            // Each shape a component, the answer one of them: the page line's page is the getDocument answer's PageRecord.
            var document = context.Document!;
            var shapes = new List<Microsoft.OpenApi.IOpenApiSchema>();
            foreach (var type in lines) shapes.Add(await LineShapeAsync(context, document, type, ct));
            media.Schema = new Microsoft.OpenApi.OpenApiSchema { OneOf = shapes };
            if (lines != PageLines) answer.Content[Json] = new Microsoft.OpenApi.OpenApiMediaType { Schema = shapes[0] };
        }));

    private static async Task<Microsoft.OpenApi.IOpenApiSchema> LineShapeAsync(Microsoft.AspNetCore.OpenApi.OpenApiOperationTransformerContext context,
        Microsoft.OpenApi.OpenApiDocument document, Type type, CancellationToken ct)
    {
        if (document.Components?.Schemas?.ContainsKey(type.Name) != true)
            document.AddComponent(type.Name, await context.GetOrCreateSchemaAsync(type, null, ct));
        return new Microsoft.OpenApi.OpenApiSchemaReference(type.Name, document);
    }
}
