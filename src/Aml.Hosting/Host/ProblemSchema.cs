using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Aml.Hosting.Host;

/// <summary>What the OpenAPI document says of a problem answer (pipeline-api-and-batch.md#errors), for either host: the
/// statuses of an operation, and one schema of the shape <see cref="ProblemResponses"/> writes.</summary>
public static class ProblemSchema
{
    public static TBuilder ProducesProblems<TBuilder>(this TBuilder builder, params int[] statuses) where TBuilder : IEndpointConventionBuilder
    {
        foreach (var status in statuses) builder.ProducesProblem(status);
        return builder;
    }

    public static IServiceCollection AddProblemSchema(this IServiceCollection services) =>
        services.ConfigureAll<OpenApiOptions>(o => o.AddSchemaTransformer((schema, context, _) =>
        {
            if (context.JsonTypeInfo.Type == typeof(ProblemDetails)) Describe(schema);
            return Task.CompletedTask;
        }));

    private static void Describe(OpenApiSchema schema)
    {
        schema.Description = "An RFC 9457 problem.";
        schema.Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["type"] = Text("The problem's code, as its entry in the code catalog: " + ProblemResponses.Type("{code}")),
            ["title"] = Text("The code's name"),
            ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32", Description = "The HTTP status" },
            ["detail"] = Text("What is wrong"),
            ["errors"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Description = "What is wrong where; an entry's fields depend on the code",
                Items = new OpenApiSchema { Type = JsonSchemaType.Object },
            },
            ["fix"] = Text("What to send instead"),
            ["traceId"] = Text("The request's id in the host's telemetry"),
        };
        schema.Required = new HashSet<string>(StringComparer.Ordinal) { "type", "title", "status", "detail", "errors", "fix" };
    }

    private static OpenApiSchema Text(string description) => new() { Type = JsonSchemaType.String, Description = description };
}
