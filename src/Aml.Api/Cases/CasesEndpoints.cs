using Aml.Api.Host;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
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
        .WithRequestBody(typeof(CaseUploadForm), typeof(BatchItemRequest))
        .Produces<CaseSummary>(StatusCodes.Status201Created)
        .Produces<CaseSummary>()
        .WithSummary(CasesEndpointWords.CreateSummary)
        .WithDescription(CasesEndpointWords.CreateDescription)
        .WithExample(Examples.CaseSummary, "201", "200")
        .WithName("createCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 409, 413, 503);

    private static void MapReanalyzeCase(this RouteGroupBuilder cases) =>
        cases.MapPost("/{caseId}/analyses", ReanalyzeCaseAsync)
        .WithRequestBody(typeof(ReanalysisForm))
        .Produces<CaseSummary>()
        .WithSummary(CasesEndpointWords.ReanalyzeSummary)
        .WithDescription(CasesEndpointWords.ReanalyzeDescription)
        .WithName("reanalyzeCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 408, 409, 413, 415, 503);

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
        .ProducesProblems(404);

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
        var (taken, refused) = await intake.CreateAsync(sent.SubjectRef, new TriggerEventId(sent.TriggerEventId), sent.Upload, ct);
        if (taken is null) return CaseProblems.Documents(refused!);
        if (!taken.Created) return View(taken.Summary);
        request.HttpContext.Response.Headers.Location = $"{BusinessApi.Root}/cases/{taken.Summary.CaseId}";
        return View(taken.Summary, StatusCodes.Status201Created);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> ReanalyzeCaseAsync(
        CaseId caseId, IFormFileCollection files, HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var form = await request.ReadFormAsync(ct);
        if (RequestFields.Unknown<ReanalysisForm>(form) is { } unknown) return unknown;
        if (SearchListField(form, out var searchList) is { } searchError) return searchError;
        var (sent, filesRefused) = await SentFilesAsync(files, ct);
        if (sent is null) return filesRefused!;
        var (summary, refused) = await intake.ReanalyzeAsync(caseId, new(sent, [.. form["documentIds"].OfType<string>()], searchList, PageUrls.None), ct);
        if (refused is not null) return CaseProblems.Documents(refused);
        return summary is null ? TypedResults.NotFound() : View(summary);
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
        if (view is not (null or "full" or "summary"))
            return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=full or view=summary.", new { parameter = "view" });
        if (view == "summary") return await stored.GetSummaryAsync(caseId, ct) is { } summary ? View(summary) : TypedResults.NotFound();
        return await stored.GetDetailAsync(caseId, ct) is { } detail ? View(detail) : TypedResults.NotFound();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<AlertExplanation>, JsonHttpResult<AlertSummary>, NotFound, ProblemHttpResult>> GetAlertAsync(
        CaseId caseId, int alert, string? view, int? revision, StoredCases stored, CancellationToken ct)
    {
        if (view is not (null or "detail" or "summary"))
            return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=detail or view=summary.", new { parameter = "view" });
        if (await stored.GetAlertAsync(caseId, alert, revision, ct) is not var (rev, explained)) return TypedResults.NotFound();
        return view == "summary" ? View(CaseViews.Alert(caseId, rev, explained)) : View(explained);
    }

    private static async Task<Results<JsonHttpResult<IReadOnlyList<RevisionLine>>, NotFound>> ListRevisionsAsync(CaseId caseId, StoredCases stored, CancellationToken ct) =>
        await stored.GetRevisionsAsync(caseId, ct) is { } list ? View(list) : TypedResults.NotFound();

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

    private static JsonHttpResult<T> View<T>(T value, int status = StatusCodes.Status200OK) => TypedResults.Json(value, AmlJson.Options, statusCode: status);
}

internal sealed record CaseUploadForm(string SubjectRef, string TriggerEventId, IFormFileCollection Files, IReadOnlyList<string>? DocumentIds, bool? SearchList,
    IReadOnlyList<string>? PageUrls);

internal sealed record FindCasesRequest(string? SubjectRef, string? TriggerEventId, int? PageSize, string? PageToken);

internal sealed record ReanalysisForm(IFormFileCollection Files, IReadOnlyList<string>? DocumentIds, bool? SearchList);
