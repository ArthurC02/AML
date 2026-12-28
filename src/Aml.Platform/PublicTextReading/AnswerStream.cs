using Aml.Contracts.PublicTextReading;
using Aml.Contracts.Search;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Aml.Platform.PublicTextReading;

internal sealed class AnswerStream<TLine>(IReadOnlyList<string> keys, IAsyncEnumerable<TLine> lines, Func<TLine, string> keyOf)
    : IResult, Microsoft.AspNetCore.Http.Metadata.IEndpointMetadataProvider
{
    public object? Head { get; init; }

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var headAlone = Head is not null && HeadAlone(httpContext.Request);
        httpContext.Response.StatusCode = StatusCodes.Status200OK;
        httpContext.Response.ContentType = headAlone ? AnswerLineSchemas.Json : GetDocumentsRequest.MediaType;
        await httpContext.Response.StartAsync(httpContext.RequestAborted);
        var answer = new AnswerLines(httpContext.Response.Body, keys, httpContext.RequestServices.GetRequiredService<TimeProvider>());
        if (Head is not null) await answer.LineAsync(Head, httpContext.RequestAborted);
        if (!headAlone) await answer.WriteAsync(lines, keyOf, httpContext.RequestAborted);
    }

    private static bool HeadAlone(HttpRequest request) =>
        request.GetTypedHeaders().Accept is { Count: > 0 } accepted && accepted.All(a => a.MediaType.Equals(AnswerLineSchemas.Json, StringComparison.OrdinalIgnoreCase));

    public static void PopulateMetadata(System.Reflection.MethodInfo method, EndpointBuilder builder) =>
        builder.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(TLine), [GetDocumentsRequest.MediaType]));
}

internal static class AnswerLineSchemas
{
    public const string Json = "application/json";

    private static readonly Dictionary<string, (Type? Head, Type Line)> Lines = new(StringComparer.Ordinal)
    {
        ["getDocuments"] = (null, typeof(DocumentLine)),
        ["readUrls"] = (typeof(ReadUrlsResponse), typeof(DocumentLine)),
        ["searchWeb"] = (typeof(SearchWebResponse), typeof(DocumentLine)),
        ["readText"] = (null, typeof(ReadTextLine)),
    };

    public static void Add(IServiceCollection services) =>
        services.Configure<OpenApiOptions>("v1", o => o.AddOperationTransformer(async (operation, context, ct) =>
        {
            if (!Lines.TryGetValue(operation.OperationId ?? "", out var lines) || operation.Responses is null || !operation.Responses.TryGetValue("200", out var answer)
                || answer.Content is null || !answer.Content.TryGetValue(GetDocumentsRequest.MediaType, out var media))
                return;
            var shapes = new List<IOpenApiSchema>();
            foreach (var type in new[] { lines.Head, lines.Line, typeof(LinesWaiting), typeof(LinesEnd) }.OfType<Type>()) shapes.Add(await LineShapeAsync(context, type, ct));
            media.Schema = new OpenApiSchema { OneOf = shapes };
            if (lines.Head is not null) answer.Content[Json] = new OpenApiMediaType { Schema = shapes[0] };
        }));

    private static async Task<IOpenApiSchema> LineShapeAsync(OpenApiOperationTransformerContext context, Type type, CancellationToken ct)
    {
        var document = context.Document!;
        if (document.Components?.Schemas?.ContainsKey(type.Name) != true)
            document.AddComponent(type.Name, await context.GetOrCreateSchemaAsync(type, null, ct));
        return new OpenApiSchemaReference(type.Name, document);
    }
}
