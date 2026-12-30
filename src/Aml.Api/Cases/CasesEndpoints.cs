using Aml.Api.Host;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;
using static Aml.Api.Cases.CaseUploads;

namespace Aml.Api.Cases;

internal static class CasesEndpoints
{
    public static void MapCases(this IEndpointRouteBuilder app)
    {
        var cases = app.MapGroup("/cases").DisableAntiforgery();
        cases.MapCreateCase();
        cases.MapReanalyzeCase();
        cases.MapCaseProgress();
        cases.MapFindCases();
        cases.MapGetCase();
        cases.MapGetAlert();
        cases.MapCaseCandidates();
        cases.MapListRevisions();
        cases.MapGetRevision();
        cases.MapCaseReport();
    }

    private static void MapCreateCase(this RouteGroupBuilder cases) =>
        cases.MapPost("/", CreateCaseAsync)
        .WithRequestBody(typeof(CaseUploadForm), typeof(CreateCaseRequest))
        .Produces<CaseSummary>(StatusCodes.Status202Accepted)
        .WithSummary(CasesEndpointWords.CreateSummary)
        .WithDescription(CasesEndpointWords.CreateDescription)
        .WithExample(Examples.CaseQueued, "202")
        .WithName("createCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 413);

    private static void MapReanalyzeCase(this RouteGroupBuilder cases) =>
        cases.MapPost("/{caseId}/analyses", ReanalyzeCaseAsync)
        .WithRequestBody(typeof(ReanalysisForm))
        .Produces<CaseSummary>(StatusCodes.Status202Accepted)
        .WithSummary(CasesEndpointWords.ReanalyzeSummary)
        .WithDescription(CasesEndpointWords.ReanalyzeDescription)
        .WithName("reanalyzeCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 408, 413, 415);

    private static void MapFindCases(this RouteGroupBuilder cases) =>
        cases.MapPost("/search", FindCasesAsync)
        .Produces<CasePage>()
        .WithSummary(CasesEndpointWords.FindSummary)
        .WithDescription(CasesEndpointWords.FindDescription)
        .WithName("findCases")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 413, 415);

    private static void MapGetCase(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}", GetCaseAsync)
        .Produces<CaseDetail>()
        .WithOkOneOfByView(nameof(CaseDetail), nameof(CaseSummary))
        .WithSummary(CasesEndpointWords.GetSummary)
        .WithDescription(CasesEndpointWords.GetDescription)
        .WithViewExample(Examples.CaseSummary, "summary")
        .WithName("getCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    private static void MapGetAlert(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/alerts/{alert:int}", GetAlertAsync)
        .Produces<AlertSummary>()
        .WithOkOneOfByView(nameof(AlertExplanation), nameof(AlertSummary))
        .WithSummary(CasesEndpointWords.GetAlertSummary)
        .WithDescription(CasesEndpointWords.GetAlertDescription)
        .WithViewExample(Examples.AlertSummary, "summary")
        .WithName("getAlert")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    private static void MapListRevisions(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/revisions", ListRevisionsAsync)
        .Produces<IReadOnlyList<RevisionLine>>()
        .WithSummary(CasesEndpointWords.ListRevisionsSummary)
        .WithDescription(CasesEndpointWords.ListRevisionsDescription)
        .WithName("listRevisions")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    private static void MapGetRevision(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/revisions/{revision:int}", GetRevisionAsync)
        .Produces<AnalysisRecord>()
        .WithSummary(CasesEndpointWords.GetRevisionSummary)
        .WithDescription(CasesEndpointWords.GetRevisionDescription)
        .WithName("getRevision")
        .WithTags(Tags.Cases)
        .ProducesProblems(404);

    private static async Task<Results<JsonHttpResult<CaseSummary>, ProblemHttpResult>> CreateCaseAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var (sent, error) = request.HasFormContentType ? await CaseCreation.ReadFormAsync(request, ct) : await CaseCreation.ReadJsonAsync(request, ct);
        if (sent is null) return error!;
        return Accepted(request, await intake.CreateAsync(sent.Asked, sent.Upload, ct));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> ReanalyzeCaseAsync(
        CaseId caseId, IFormFileCollection files, HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var form = await request.ReadFormAsync(ct);
        if (RequestFields.Unknown<ReanalysisForm>(form) is { } unknown) return unknown;
        var (sent, refused) = await ReadUploadAsync(form, files, ct);
        if (sent is null) return refused!;
        return await intake.ReanalyzeAsync(caseId, sent, ct) is { } summary ? Accepted(request, summary) : TypedResults.NotFound();
    }

    internal static JsonHttpResult<CaseSummary> Accepted(HttpRequest request, CaseSummary summary)
    {
        request.HttpContext.Response.Headers.Location = $"{BusinessApi.Root}/cases/{summary.CaseId}";
        return TypedResults.Json(summary, AmlJson.Options, statusCode: StatusCodes.Status202Accepted);
    }

    private static async Task<Results<JsonHttpResult<CasePage>, ProblemHttpResult>> FindCasesAsync(FindCasesRequest request, StoredCases stored, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.SubjectRef) && string.IsNullOrEmpty(request.TriggerEventId))
            return ProblemResponses.Invalid("Give subjectRef, triggerEventId or both.", "Send {\"subjectRef\": \"…\"} or {\"triggerEventId\": \"…\"}.", new { parameter = "subjectRef" });
        if (Problems.Paging(request.PageSize, request.PageToken, out var page) is { } paging) return paging;
        var query = new CaseQuery(NullIfEmpty(request.SubjectRef), NullIfEmpty(request.TriggerEventId) is { } trigger ? new TriggerEventId(trigger) : null);
        return View(await stored.SearchAsync(query, page, ct));
    }

    private static async Task<Results<JsonHttpResult<CaseDetail>, JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> GetCaseAsync(
        CaseId caseId, string? view, StoredCases stored, CancellationToken ct)
    {
        if (Problems.View(view, whole: "full") is { } unknown) return unknown;
        if (view == "summary") return await stored.GetSummaryAsync(caseId, ct) is { } summary ? View(summary) : TypedResults.NotFound();
        return await stored.GetDetailAsync(caseId, ct) is { } detail ? View(detail) : TypedResults.NotFound();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<AlertExplanation>, JsonHttpResult<AlertSummary>, NotFound, ProblemHttpResult>> GetAlertAsync(
        CaseId caseId, int alert, string? view, int? revision, StoredCases stored, CancellationToken ct)
    {
        if (Problems.View(view, whole: "detail") is { } unknown) return unknown;
        if (await stored.GetAlertAsync(caseId, alert, revision, ct) is not var (rev, explained)) return TypedResults.NotFound();
        return view == "summary" ? View(CaseViews.Alert(caseId, rev, explained)) : View(explained);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<IReadOnlyList<RevisionLine>>, NotFound, ProblemHttpResult>> ListRevisionsAsync(
        CaseId caseId, string? after, int? pageSize, StoredCases stored, CancellationToken ct)
    {
        if (Problems.Numbered(after, pageSize, out var page) is { } paging) return paging;
        return await stored.GetRevisionsAsync(caseId, page, ct) is { } list ? View(list) : TypedResults.NotFound();
    }

    private static async Task<Results<JsonHttpResult<AnalysisRecord>, NotFound>> GetRevisionAsync(CaseId caseId, int revision, ICaseStore store, CancellationToken ct) =>
        await store.GetAnalysisAsync(caseId, revision, ct) is { } analysis ? View(analysis) : TypedResults.NotFound();

    private static RouteHandlerBuilder WithRequestBody(this RouteHandlerBuilder builder, Type form, Type? json = null) =>
        builder.AddOpenApiOperationTransformer(async (op, ctx, ct) =>
        {
            var content = new Dictionary<string, OpenApiMediaType> { ["multipart/form-data"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(form, cancellationToken: ct) } };
            if (json is not null) content["application/json"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(json, cancellationToken: ct) };
            op.RequestBody = new OpenApiRequestBody { Required = true, Content = content };
        });

    private static RouteHandlerBuilder WithOkOneOfByView(this RouteHandlerBuilder builder, string defaultViewSchema, string summaryViewSchema) =>
        builder.AddOpenApiOperationTransformer((op, ctx, ct) =>
        {
            op.Responses!["200"].Content!["application/json"].Schema = new OpenApiSchema
            {
                OneOf = [new OpenApiSchemaReference(defaultViewSchema, ctx.Document), new OpenApiSchemaReference(summaryViewSchema, ctx.Document)],
            };
            return Task.CompletedTask;
        });

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    internal static JsonHttpResult<T> View<T>(T value) => TypedResults.Json(value, AmlJson.Options, statusCode: StatusCodes.Status200OK);
}

internal sealed record CaseUploadForm(string SubjectRef, string TriggerEventId, IFormFileCollection Files, bool? SearchList, IReadOnlyList<string>? PageUrls);

internal sealed record FindCasesRequest(string? SubjectRef, string? TriggerEventId, int? PageSize, string? PageToken);

internal sealed record ReanalysisForm(IFormFileCollection Files, bool? SearchList, IReadOnlyList<string>? PageUrls);
