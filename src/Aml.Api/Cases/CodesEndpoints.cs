using Aml.Api.Host;
using Aml.Core.Cases.Codes;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Codes;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Api.Cases;

internal static class CodesEndpoints
{
    public static void MapCodes(this IEndpointRouteBuilder app)
    {
        app.MapGet("/codes", ListCodes)
            .WithSummary(CodesEndpointWords.ListCodesSummary)
            .WithDescription(CodesEndpointWords.ListCodesDescription)
            .WithName("listCodes")
            .WithTags(Tags.ReferenceData);

        app.MapGet("/codes/{code}", GetCode)
            .WithSummary(CodesEndpointWords.GetCodeSummary)
            .WithDescription(CodesEndpointWords.GetCodeDescription)
            .WithName("getCode")
            .WithTags(Tags.ReferenceData)
            .ProducesProblems(400, 404);

        app.MapSchemas();
    }

    private static void MapSchemas(this IEndpointRouteBuilder app)
    {
        app.MapGet("/schemas", ListSchemas)
            .WithSummary(CodesEndpointWords.ListSchemasSummary)
            .WithDescription(CodesEndpointWords.ListSchemasDescription)
            .WithName("listSchemas")
            .WithTags(Tags.ReferenceData);

        app.MapGet("/schemas/{name}", GetSchema)
            .WithSummary(CodesEndpointWords.GetSchemaSummary)
            .WithDescription(CodesEndpointWords.GetSchemaDescription)
            .WithName("getSchema")
            .WithTags(Tags.ReferenceData)
            .ProducesProblems(404);
    }

    private static Ok<CodeList> ListCodes(string? kind) =>
        TypedResults.Ok(new CodeList(CodeCatalog.Version, CodeCatalog.Table.All.Values.Where(e => kind is null || e.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)).ToList()));

    private static Results<Ok<CodeEntry>, NotFound, ProblemHttpResult> GetCode(string code, string? kind) =>
        CodeCatalog.Table.Entries(code).Where(e => kind is null || e.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase)).ToList() switch
        {
            [] => TypedResults.NotFound(),
            [var e] => TypedResults.Ok(e),
            var several => ProblemResponses.Invalid($"{CodeTable.Key(code)} is a code of several kinds: {string.Join(", ", several.Select(e => e.Kind))}.",
                "Send kind= with one of the kinds named.", new { parameter = "kind" }),
        };

    private static Ok<SchemaList> ListSchemas() => TypedResults.Ok(new SchemaList(StoredFormat.Version, [.. CaseSchemas.Schemas.Keys]));

    private static Results<ContentHttpResult, NotFound> GetSchema(string name) =>
        CaseSchemas.Schemas.TryGetValue(name, out var type)
            ? TypedResults.Content(CaseSchemas.Schema(type).ToJsonString(), "application/schema+json")
            : TypedResults.NotFound();
}

internal sealed record CodeList(string Version, IReadOnlyList<CodeEntry> Codes);

internal sealed record SchemaList(int SchemaVersion, IReadOnlyList<string> Names);
