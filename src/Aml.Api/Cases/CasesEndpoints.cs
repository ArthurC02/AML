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
        .WithSummary("Create a Case from the export files and run the first analysis; 201 when created, 200 when it already existed")
        .WithDescription("Send multipart form fields subjectRef, triggerEventId and files (案件資訊*.txt, 名單資料_<id>.txt, the customer or related-party files and any 新聞資訊_<id>.txt or 新聞資訊<n>_<id>.txt, or the same pages as HTML), or JSON {subjectRef, triggerEventId, files: {name: text}} as one batch item. documentIds (a repeated form field, or a JSON array) names received pages (POST /api/v1/documents) to screen the subject against as well: each person on a page whose name is EXACT against the subject's becomes an alert with profileKey WEB:<documentId>-<n> (retrieval mode SOURCE_PAGE); every person is listed in the revision's pages, candidate or not. The page version used is kept with the Case's input, so a re-analysis reads the same text. A page still PENDING is DOCUMENT_NOT_READY (409); an unknown, REFUSED or FAILED page is DOCUMENT_UNUSABLE (400). pageUrls (a repeated form field, or a JSON array, at most 500) gives the URLs of pages to screen the subject against without waiting for them: all are submitted in one call as POST /api/v1/documents submits them, each page already READ is pinned in the first revision as a documentIds page is, and the Case is analysed at once; the pages still being read are pinned by the Case's PIN_CASE_DOCUMENTS job once they settle (or CaseDocuments:MaxWaitMinutes has passed), as one new revision. A URL that breaks a rule, or more than 500, refuses the request with 400 INVALID_REQUEST, errors[] giving each URL's index and the rule, never the URL. The answer's pageUrls counts the pages pinned, still being read and not read; documentPinning is the Case's job (status PENDING or RUNNING while pages are being read); each URL's outcome is the revision's result.requestedDocuments (page id, status, use). The source URLs of every list Profile with an ADVERSE_MEDIA condition are read in the same way after the pageUrls, without being sent: the page is that Profile's attached news and no candidate of its own; one that breaks a URL rule is left out and refuses nothing. searchList=true (a form field, or a JSON boolean) also searches the list database for the subject: every Profile holding the subject's document, or with an alias whose name key or whole-name reading equals one of the subject's names, becomes an alert (retrieval mode INDEX_SEARCH), at most 100, the rest listed as not evaluated; the candidates found and each one's Profile text are kept with the Case's input (名單搜尋.json, 名單資料_<id>.txt; the bank's file of a candidate-table row wins; a Profile or news file for a Profile outside the table is INPUT_UNREADABLE, NOT_IN_CASE_TABLE), so a re-analysis screens the same candidates. A 名單資料_<id> file whose body declares another Profile_ID is INPUT_UNREADABLE, PROFILE_ID_MISMATCH. With searchList, a list still being imported answers 503 LIST_CHANGING with Retry-After; the same request can be sent again. With Platform:Url set, a public-data platform that cannot be used (unreachable, past its timeout, a server error) does not stop the Case: it is analysed and a revision written with what the bank holds, the pages of pageUrls and documentIds counted as still being read and the attached news marked as not read yet (newsDigests notRead, STAGE_NEWS_NOT_READ), and the Case's PIN_CASE_DOCUMENTS job reads them once the platform answers, as a newer revision, for at most CaseDocuments:MaxWaitMinutes; past it a last revision marks the news still not read as WAIT_OVER. The Case information and subject files stay required. One Case per trigger event and subject: repeating the same triggerEventId and subjectRef returns the existing Case with 200; a Case whose first analysis failed has no revision yet and is still being created, so the request that writes its first revision answers 201 with Location. Returns the Case summary with links to its alerts and its full revision. Example: GC-03 gives result REVIEW with one alert, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithExample(Examples.CaseSummary, "201", "200")
        .WithName("createCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 409, 413, 503);

    private static void MapReanalyzeCase(this RouteGroupBuilder cases) =>
        cases.MapPost("/{caseId}/analyses", ReanalyzeCaseAsync)
        .WithRequestBody(typeof(ReanalysisForm))
        .Produces<CaseSummary>()
        .WithSummary("Run a new analysis revision with updated input files; returns the Case summary")
        .WithDescription("Send the full set of export files again, as multipart, as for POST /api/v1/cases, when the bank files of an existing Case changed, with documentIds again for every received page the revision is to use: a page is read as it is stored now, so a page fetched again since the last revision is used only here. The adverse-news Profiles' source URLs are read as for POST /api/v1/cases, those still being read coming as one more revision. searchList=true searches the list database again as it is now, as for POST /api/v1/cases; without it the revision has no list search; a list still being imported answers 503 LIST_CHANGING with Retry-After. With Platform:Url set, a public-data platform that cannot be used does not stop the analysis, as for POST /api/v1/cases: a page named again that the Case's latest input holds is taken from there, and what the platform did not give is marked as not read yet and comes as one more revision. When other analyses of the Case take its revision number at every attempt, the answer is 409 REVISION_CONFLICT and no revision is written; the same request can be sent again. A revision that is not complete does not replace the effective result.")
        .WithName("reanalyzeCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 408, 409, 413, 415, 503);

    private static void MapFindCases(this RouteGroupBuilder cases) =>
        cases.MapPost("/search", FindCasesAsync)
        .Produces<CasePage>()
        .WithSummary("Find Cases by subject and/or trigger event, oldest first, one page at a time")
        .WithDescription("Send JSON {subjectRef, triggerEventId, pageSize, pageToken} with subjectRef, triggerEventId or both; they travel in the body because URLs are logged. Returns one page of Cases and nextPageToken when more follow; pass it back as pageToken. pageSize is 1 to 100, 20 when left out.")
        .WithName("findCases")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 413, 415);

    private static void MapGetCase(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}", GetCaseAsync)
        .Produces<CaseDetail>()
        .WithOkOneOfByView(nameof(CaseDetail), nameof(CaseSummary))
        .WithSummary("One Case: view=full (default) with the full record of its effective revision, view=summary with the result, a conclusion and one line per alert")
        .WithDescription("view=full returns the Case and the full record of its effective revision: result, explanation, lineage and data quality, with identifier values. Both views give documentPinning, the Case's PIN_CASE_DOCUMENTS job, when it was given pageUrls still being read. view=summary holds no identifier values and, of personal data, only names; alerts are ordered by review priority, at most 10 are listed and the rest counted in omitted. A result with no alert is not nobody found while judgmentLookup, the latest judgment lookup's status, complete, incomplete codes and coverage, is not complete, or webSearch, the latest search's status and documentsNotRead, is not COMPLETED with 0; each is absent when the Case never asked for one. Example (view=summary): GC-03 gives result REVIEW with one alert, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithViewExample(Examples.CaseSummary, "summary")
        .WithName("getCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    private static void MapGetAlert(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/alerts/{alert:int}", GetAlertAsync)
        .Produces<AlertSummary>()
        .WithOkOneOfByView(nameof(AlertExplanation), nameof(AlertSummary))
        .WithSummary("One alert of the effective revision (or ?revision=): view=detail (default) with the full explanation, view=summary without compared values")
        .WithDescription("view=detail returns the alert explanation with the compared subject and Profile values. view=summary gives the decisive evidence, reason codes and wouldChangeIf without values. wouldChangeIf names the stage 3 row a comparable document or full DOB would move the identity decision to; it never states an external result. Codes are explained at /api/v1/codes/{code}. Example (view=summary): GC-03 alert 1 has sourceConditions [OFFICIAL_WANTED_LIST], identityDecision PROBABLE_MATCH at stage 3 row 4 and pairResult REVIEW.")
        .WithViewExample(Examples.AlertSummary, "summary")
        .WithName("getAlert")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

    private static void MapListRevisions(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/revisions", ListRevisionsAsync)
        .Produces<IReadOnlyList<RevisionLine>>()
        .WithSummary("Every analysis revision: time, result, whether it is effective and how many changes it made")
        .WithDescription("The analysis history of a Case and which revision is effective.")
        .WithName("listRevisions")
        .WithTags(Tags.Cases)
        .ProducesProblems(404);

    private static void MapGetRevision(this RouteGroupBuilder cases) =>
        cases.MapGet("/{caseId}/revisions/{revision:int}", GetRevisionAsync)
        .Produces<AnalysisRecord>()
        .WithSummary("The full record of one revision: result, explanation, lineage and data quality")
        .WithDescription("The audit record: nothing is left out, so it holds identifier values. Lineage gives the input file hashes, the Profile versions and the rule versions. Field meanings are in /api/v1/schemas/revision, codes at /api/v1/codes/{code}.")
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
        return View(await stored.SearchAsync(query, page.Size, page.After, ct));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<JsonHttpResult<CaseDetail>, JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> GetCaseAsync(
        CaseId caseId, string? view, StoredCases stored, CaseDocumentsService caseDocuments, CancellationToken ct)
    {
        if (view is not (null or "full" or "summary"))
            return ProblemResponses.Invalid($"Unknown view '{view}'.", "Send view=full or view=summary.", new { parameter = "view" });
        var job = await caseDocuments.JobAsync(caseId, ct);
        if (view == "summary")
            return await stored.GetSummaryAsync(caseId, ct) is { } s ? View(s with { DocumentPinning = job }) : TypedResults.NotFound();
        return await stored.GetDetailAsync(caseId, ct) is { } d ? View(d with { DocumentPinning = job }) : TypedResults.NotFound();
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
