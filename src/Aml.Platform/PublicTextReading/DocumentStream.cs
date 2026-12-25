using Aml.Contracts.PublicTextReading;
using Aml.Contracts.Search;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Platform.PublicTextReading;

internal sealed class DocumentStream(IReadOnlyList<string> documentIds, IAsyncEnumerable<SettledDocument> documents, TimeProvider clock, Func<Stream, CancellationToken, Task>? head = null)
    : IResult, Microsoft.AspNetCore.Http.Metadata.IEndpointMetadataProvider
{
    public static DocumentStream Under<T>(T head, IEnumerable<DocumentId> submitted, DocumentReceiver documents, TimeProvider clock, int? waitSeconds, bool? includeText, CancellationToken ct)
    {
        List<DocumentId> ids = [.. submitted.Distinct()];
        return new DocumentStream([.. ids.Select(id => id.ToString())], Documents(documents, ids, waitSeconds, includeText, ct), clock, (body, stop) => DocumentLines.LineAsync(body, head, stop));
    }

    public static IAsyncEnumerable<SettledDocument> Documents(DocumentReceiver documents, IReadOnlyList<DocumentId> ids, int? waitSeconds, bool? includeText, CancellationToken ct) =>
        documents.GetAllAsync(ids, TimeSpan.FromSeconds(waitSeconds ?? 0), ct).Select(settled => includeText == true ? settled : settled with { Record = Evidence(settled.Record) });

    public static DocumentRecord? Evidence(DocumentRecord? document) => document is null ? null : document with { Text = null };

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var headAlone = head is not null && HeadAlone(httpContext.Request);
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = headAlone ? Json : GetDocumentsRequest.MediaType;
        await httpContext.Response.StartAsync(httpContext.RequestAborted);
        if (head is not null) await head(httpContext.Response.Body, httpContext.RequestAborted);
        if (!headAlone) await DocumentLines.WriteAsync(httpContext.Response.Body, documentIds, documents, clock, httpContext.RequestAborted);
    }

    private const string Json = "application/json";

    private static bool HeadAlone(HttpRequest request) =>
        request.GetTypedHeaders().Accept is { Count: > 0 } accepted && accepted.All(a => a.MediaType.Equals(Json, StringComparison.OrdinalIgnoreCase));

    public static void PopulateMetadata(System.Reflection.MethodInfo method, EndpointBuilder builder) =>
        builder.Metadata.Add(new Microsoft.AspNetCore.Http.ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(DocumentLine), [GetDocumentsRequest.MediaType]));

    private static readonly Type[] DocumentLineTypes = [typeof(DocumentLine), typeof(DocumentsWaiting), typeof(DocumentsEnd)];

    private static readonly Dictionary<string, Type[]> Lines = new(StringComparer.Ordinal)
    {
        ["getDocuments"] = DocumentLineTypes,
        ["readUrls"] = [typeof(ReadUrlsResponse), .. DocumentLineTypes],
        ["searchWeb"] = [typeof(SearchWebResponse), .. DocumentLineTypes],
    };

    public static void AddDocumentLinesSchema(IServiceCollection services) =>
        services.Configure<Microsoft.AspNetCore.OpenApi.OpenApiOptions>("v1", o => o.AddOperationTransformer(async (operation, context, ct) =>
        {
            if (!Lines.TryGetValue(operation.OperationId ?? "", out var lines) || operation.Responses is null || !operation.Responses.TryGetValue("200", out var answer)
                || answer.Content is null || !answer.Content.TryGetValue(GetDocumentsRequest.MediaType, out var media))
                return;
            var document = context.Document!;
            var shapes = new List<Microsoft.OpenApi.IOpenApiSchema>();
            foreach (var type in lines) shapes.Add(await LineShapeAsync(context, document, type, ct));
            media.Schema = new Microsoft.OpenApi.OpenApiSchema { OneOf = shapes };
            if (lines != DocumentLineTypes) answer.Content[Json] = new Microsoft.OpenApi.OpenApiMediaType { Schema = shapes[0] };
        }));

    private static async Task<Microsoft.OpenApi.IOpenApiSchema> LineShapeAsync(Microsoft.AspNetCore.OpenApi.OpenApiOperationTransformerContext context,
        Microsoft.OpenApi.OpenApiDocument document, Type type, CancellationToken ct)
    {
        if (document.Components?.Schemas?.ContainsKey(type.Name) != true)
            document.AddComponent(type.Name, await context.GetOrCreateSchemaAsync(type, null, ct));
        return new Microsoft.OpenApi.OpenApiSchemaReference(type.Name, document);
    }
}
