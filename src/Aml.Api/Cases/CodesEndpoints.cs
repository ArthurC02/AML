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
            .WithSummary("Every code the system emits: kind, Chinese name, meaning, the rule that emits it and its document section")
            .WithDescription("Filter with kind (IDENTITY_REASON, EVIDENCE_DETAIL, DATA_QUALITY, PROBLEM, …). A value with detail attached (SOFT_DIFFERENCE（…）, ENCODING_FALLBACK:<file>) is listed under its key. HIT and UNKNOWN serve several kinds and are listed once, under CONDITION_STATUS; another code may be listed under several kinds, once a kind.")
            .WithName("listCodes")
            .WithTags(Tags.ReferenceData);

        app.MapGet("/codes/{code}", GetCode)
            .WithSummary("One code; a value with detail attached is looked up by its key")
            .WithDescription("The meaning of a code found in a response: its kind, Chinese name, meaning, the rule that emits it and the document section that defines the rule in full. A code that exists under several kinds (an evidence strength's HIGH and a review priority's, say) needs kind; without it the answer is an INVALID_REQUEST problem naming the kinds.")
            .WithName("getCode")
            .WithTags(Tags.ReferenceData)
            .ProducesProblems(400, 404);

        app.MapSchemas();
    }

    private static void MapSchemas(this IEndpointRouteBuilder app)
    {
        app.MapGet("/schemas", ListSchemas)
            .WithSummary("Names of the published JSON Schemas and the schema version")
            .WithDescription("The schema names of the stored records and views, and the current schemaVersion.")
            .WithName("listSchemas")
            .WithTags(Tags.ReferenceData);

        app.MapGet("/schemas/{name}", GetSchema)
            .WithSummary("JSON Schema of a stored record: field descriptions, and x-sensitivity (PERSONAL, IDENTIFIER) on personal data")
            .WithDescription("Validates or interprets a stored record or a view. x-sensitivity (personal data) is published only here, for the schemas GET /api/v1/schemas names.")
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
