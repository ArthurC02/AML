using System.Text.Json;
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
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal static class CasesEndpoints
{
    public static void MapCases(this IEndpointRouteBuilder app)
    {
        var cases = app.MapGroup("/cases").DisableAntiforgery(); // token-based API, no cookies

        cases.MapPost("/", CreateCaseAsync)
        .WithRequestBody(typeof(CaseUploadForm), typeof(BatchItemRequest))
        .Produces<CaseSummary>(StatusCodes.Status201Created)
        .Produces<CaseSummary>()
        .WithSummary("Create a Case from the export files and run the first analysis; 201 when created, 200 when it already existed")
        .WithDescription("Send multipart form fields subjectRef, triggerEventId and files (案件資訊*.txt, 名單資料_<id>.txt, the customer or related-party files and any 新聞資訊_<id>.txt or 新聞資訊<n>_<id>.txt, or the same pages as HTML), or JSON {subjectRef, triggerEventId, files: {name: text}} as one batch item. pageIds (a repeated form field, or a JSON array) names received pages (POST /api/v1/pages) to screen the subject against as well: each person on a page whose name is EXACT against the subject's becomes a hit with profileKey WEB:<pageId>-<n> (retrieval mode SOURCE_PAGE); every person is listed in the revision's pages, candidate or not. The page version used is kept with the Case's input, so a re-analysis reads the same text. A page still PENDING is PAGE_NOT_READY (409); an unknown, REFUSED or FAILED page is PAGE_UNUSABLE (400). pageUrls (a repeated form field, or a JSON array, at most 500) gives the URLs of pages to screen the subject against without waiting for them: all are submitted in one call as POST /api/v1/pages submits them, each page already READ is pinned in the first revision as a pageIds page is, and the Case is analysed at once; the pages still being read are pinned by the Case's PIN_CASE_PAGES job once they settle (or CasePages:MaxWaitMinutes has passed), as one new revision. A URL that breaks a rule, or more than 500, refuses the request with 400 INVALID_REQUEST, errors[] giving each URL's index and the rule, never the URL. The answer's pageUrls counts the pages pinned, still being read and not read; pageReading is the Case's job (status PENDING or RUNNING while pages are being read); each URL's outcome is the revision's result.requestedPages (page id, status, use). searchList=true (a form field, or a JSON boolean) also searches the list database for the subject: every Profile holding the subject's document, or with an alias whose name key or whole-name reading equals one of the subject's names, becomes a hit (retrieval mode INDEX_SEARCH), at most 100, the rest listed as not evaluated; the candidates found and each one's Profile text are kept with the Case's input (名單搜尋.json, 名單資料_<id>.txt; the bank's file of a candidate-table row wins; a Profile or news file for a Profile outside the table is INPUT_UNREADABLE, NOT_IN_CASE_TABLE), so a re-analysis screens the same candidates. A 名單資料_<id> file whose body declares another Profile_ID is INPUT_UNREADABLE, PROFILE_ID_MISMATCH. With searchList, a list still being imported answers 503 LIST_CHANGING with Retry-After; the same request can be sent again. With Platform:Url set, a public-data platform that cannot read the attached news or answer for a named page (unreachable, past its timeout, a server error) answers 503 PLATFORM_UNAVAILABLE and writes no revision; the same request can be sent again. The Case information and subject files stay required. One Case per alert (trigger event and subject): repeating the same triggerEventId and subjectRef returns the existing Case with 200; a Case whose first analysis failed has no revision yet and is still being created, so the request that writes its first revision answers 201 with Location. Returns the Case summary with links to its hits and its full revision. Example: GC-03 gives result REVIEW with one hit, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithExample(Examples.CaseSummary, "201", "200")
        .WithName("createCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 409, 413, 503);

        cases.MapPost("/{caseId}/analyses", ReanalyzeCaseAsync)
        .WithRequestBody(typeof(ReanalysisForm))
        .Produces<CaseSummary>()
        .WithSummary("Run a new analysis revision with updated input files; returns the Case summary")
        .WithDescription("Send the full set of export files again, as multipart, as for POST /api/v1/cases, when the bank files of an existing Case changed, with pageIds again for every received page the revision is to use: a page is read as it is stored now, so a page fetched again since the last revision is used only here. searchList=true searches the list database again as it is now, as for POST /api/v1/cases; without it the revision has no list search; a list still being imported answers 503 LIST_CHANGING with Retry-After. With Platform:Url set, a public-data platform that cannot read the attached news answers 503 PLATFORM_UNAVAILABLE and writes no revision. When other analyses of the Case take its revision number at every attempt, the answer is 409 REVISION_CONFLICT and no revision is written; the same request can be sent again. A revision that is not complete does not replace the effective result.")
        .WithName("reanalyzeCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404, 408, 409, 413, 415, 503);

        cases.MapPost("/search", FindCasesAsync)
        .Produces<CasePage>()
        .WithSummary("Find Cases by subject and/or trigger event, oldest first, one page at a time")
        .WithDescription("Send JSON {subjectRef, triggerEventId, pageSize, pageToken} with subjectRef, triggerEventId or both; they travel in the body because URLs are logged. Returns one page of Cases and nextPageToken when more follow; pass it back as pageToken. pageSize is 1 to 100, 20 when left out.")
        .WithName("findCases")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 408, 413, 415);

        cases.MapGet("/{caseId}", GetCaseAsync)
        .Produces<CaseDetail>()
        .WithOkOneOfByView(nameof(CaseDetail), nameof(CaseSummary))
        .WithSummary("One Case: view=full (default) with the full record of its effective revision, view=summary with the result, a conclusion and one line per hit")
        .WithDescription("view=full returns the Case and the full record of its effective revision: result, explanation, lineage and data quality, with identifier values. Both views give pageReading, the Case's PIN_CASE_PAGES job, when it was given pageUrls still being read. view=summary holds no identifier values and, of personal data, only names; hits are ordered by review priority, at most 10 are listed and the rest counted in omitted. A result with no hit is not nobody found while judgmentLookup, the latest judgment lookup's status, complete, incomplete codes and coverage, is not complete, or webSearch, the latest search's status and pagesNotRead, is not COMPLETED with 0; each is absent when the Case never asked for one. Example (view=summary): GC-03 gives result REVIEW with one hit, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithViewExample(Examples.CaseSummary, "summary")
        .WithName("getCase")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

        cases.MapGet("/{caseId}/hits/{hit:int}", GetHitAsync)
        .Produces<HitSummary>()
        .WithOkOneOfByView(nameof(HitExplanation), nameof(HitSummary))
        .WithSummary("One hit of the effective revision (or ?revision=): view=detail (default) with the full explanation, view=summary without compared values")
        .WithDescription("view=detail returns the hit explanation with the compared subject and Profile values. view=summary gives the decisive evidence, reason codes and wouldChangeIf without values. wouldChangeIf names the stage 3 row a comparable document or full DOB would move the identity decision to; it never states an external result. Codes are explained at /api/v1/codes/{code}. Example (view=summary): GC-03 hit 1 has sourceConditions [OFFICIAL_WANTED_LIST], identityDecision PROBABLE_MATCH at stage 3 row 4 and pairResult REVIEW.")
        .WithViewExample(Examples.HitSummary, "summary")
        .WithName("getHit")
        .WithTags(Tags.Cases)
        .ProducesProblems(400, 404);

        cases.MapCaseCandidates();

        cases.MapGet("/{caseId}/revisions", ListRevisionsAsync)
        .Produces<IReadOnlyList<RevisionLine>>()
        .WithSummary("Every analysis revision: time, result, whether it is effective and how many changes it made")
        .WithDescription("The analysis history of a Case and which revision is effective.")
        .WithName("listRevisions")
        .WithTags(Tags.Cases)
        .ProducesProblems(404);

        cases.MapGet("/{caseId}/revisions/{revision:int}", GetRevisionAsync)
        .Produces<AnalysisRecord>()
        .WithSummary("The full record of one revision: result, explanation, lineage and data quality")
        .WithDescription("The audit record: nothing is left out, so it holds identifier values. Lineage gives the input file hashes, the Profile versions and the rule versions. Field meanings are in /api/v1/schemas/revision, codes at /api/v1/codes/{code}.")
        .WithName("getRevision")
        .WithTags(Tags.Cases)
        .ProducesProblems(404);

        cases.MapCaseReport(app);
    }

    private static async Task<Results<JsonHttpResult<CaseSummary>, ProblemHttpResult>> CreateCaseAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var (taken, error) = request.HasFormContentType ? await CreateFromFormAsync(request, intake, ct) : await CreateFromJsonAsync(request, intake, ct);
        if (taken is null) return error!;
        if (!taken.Created) return View(taken.Summary);
        request.HttpContext.Response.Headers.Location = $"{BusinessApi.Root}/cases/{taken.Summary.CaseId}";
        return View(taken.Summary, StatusCodes.Status201Created);
    }

    private static async Task<Results<JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> ReanalyzeCaseAsync(
        CaseId caseId, IFormFileCollection files, HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        var form = await request.ReadFormAsync(ct);
        if (RequestFields.Unknown<ReanalysisForm>(form) is { } unknown) return unknown;
        if (SearchListField(form, out var searchList) is { } searchError) return searchError;
        var upload = new UploadedFiles(files);
        return (await intake.ReanalyzeAsync(caseId, new CaseUpload(upload.ReadAsync, [.. form["pageIds"].OfType<string>()], searchList, PageUrls.None), ct))
            .Match<Results<JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>>(
                summary => summary is null ? TypedResults.NotFound() : View(summary), refusal => CaseProblems.Refused(refusal, upload.Problem));
    }

    private static async Task<Results<JsonHttpResult<CasePage>, ProblemHttpResult>> FindCasesAsync(FindCasesRequest request, StoredCases stored, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.SubjectRef) && string.IsNullOrEmpty(request.TriggerEventId))
            return Problems.Of(Problems.InvalidRequest, "Give subjectRef, triggerEventId or both.", "Send {\"subjectRef\": \"…\"} or {\"triggerEventId\": \"…\"}.", new { parameter = "subjectRef" });
        if (Problems.Paging(request.PageSize, request.PageToken, out var size, out var after) is { } paging) return paging;
        var query = new CaseQuery(NullIfEmpty(request.SubjectRef), NullIfEmpty(request.TriggerEventId) is { } trigger ? new TriggerEventId(trigger) : null);
        return View(await stored.SearchAsync(query, size, after, ct));
    }

    private static async Task<Results<JsonHttpResult<CaseDetail>, JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> GetCaseAsync(
        CaseId caseId, string? view, StoredCases stored, CasePagesService casePages, CancellationToken ct)
    {
        if (view is not (null or "full" or "summary"))
            return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=full or view=summary.", new { parameter = "view" });
        // The job before the Case: a job read as done has written its revision, which the Case read after it holds.
        var job = await casePages.JobAsync(caseId, ct);
        if (view == "summary")
            return await stored.GetSummaryAsync(caseId, ct) is { } s ? View(s with { PageReading = job }) : TypedResults.NotFound();
        return await stored.GetDetailAsync(caseId, ct) is { } d ? View(d with { PageReading = job }) : TypedResults.NotFound();
    }

    private static async Task<Results<JsonHttpResult<HitExplanation>, JsonHttpResult<HitSummary>, NotFound, ProblemHttpResult>> GetHitAsync(
        CaseId caseId, int hit, string? view, int? revision, StoredCases stored, CancellationToken ct)
    {
        if (view is not (null or "detail" or "summary"))
            return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=detail or view=summary.", new { parameter = "view" });
        if (await stored.GetHitAsync(caseId, hit, revision, ct) is not var (rev, h)) return TypedResults.NotFound();
        return view == "summary" ? View(CaseViews.Hit(caseId, rev, h)) : View(h);
    }

    private static async Task<Results<JsonHttpResult<IReadOnlyList<RevisionLine>>, NotFound>> ListRevisionsAsync(CaseId caseId, StoredCases stored, CancellationToken ct) =>
        await stored.GetRevisionsAsync(caseId, ct) is { } list ? View(list) : TypedResults.NotFound();

    private static async Task<Results<JsonHttpResult<AnalysisRecord>, NotFound>> GetRevisionAsync(CaseId caseId, int revision, StoredCases stored, CancellationToken ct) =>
        await stored.GetAnalysisAsync(caseId, revision, ct) is { } a ? View(a) : TypedResults.NotFound();

    private static RouteHandlerBuilder WithRequestBody(this RouteHandlerBuilder builder, Type form, Type? json = null) =>
        builder.AddOpenApiOperationTransformer(async (op, ctx, ct) =>
        {
            var content = new Dictionary<string, OpenApiMediaType> { ["multipart/form-data"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(form, cancellationToken: ct) } };
            if (json is not null) content["application/json"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(json, cancellationToken: ct) };
            op.RequestBody = new OpenApiRequestBody { Required = true, Content = content };
        });

    // Each schema is referenced, not registered: registering one here inlines its nested types. ContractTests fails if a reference dangles.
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

    private static readonly string[] RefParameters = ["subjectRef", "triggerEventId"];

    private static readonly string ItemFix = $"Send subjectRef, triggerEventId and files: .txt, .html or .htm files up to {MaxSizeText} each.";

    private static async Task<(CaseTaken? Taken, ProblemHttpResult? Error)> CreateFromFormAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(ct);
        }
        // A body over the size limit or too slow is a BadHttpRequestException, itself an IOException: the exception handler
        // answers it with its own status (413, 408), not as a malformed form.
        catch (Exception e) when (e is InvalidDataException or IOException and not BadHttpRequestException)
        {
            return (null, Problems.Of(Problems.InvalidRequest, "The body is not a readable multipart form.", ItemFix, new { parameter = "body" }));
        }
        if (RequestFields.Unknown<CaseUploadForm>(form) is { } unknown) return (null, unknown);
        var (subjectRef, triggerEventId) = (form["subjectRef"].ToString(), form["triggerEventId"].ToString());
        var refErrors = RefErrors(subjectRef, triggerEventId);
        refErrors.AddRange(RefParameters.Where(p => form[p].Count > 1).Select(p => (object)new { parameter = p, problem = "REPEATED" }));
        if (refErrors.Count > 0)
            return (null, Problems.Of(Problems.InvalidRequest, $"subjectRef and triggerEventId are required, once each, up to {MaxRefLength} characters.", ItemFix, [.. refErrors]));
        if (SearchListField(form, out var searchList) is { } searchError) return (null, searchError);
        var urls = PageUrls.Read(form["pageUrls"].ToArray());
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        var upload = new UploadedFiles(form.Files);
        var taken = await intake.CreateAsync(subjectRef, new TriggerEventId(triggerEventId), new CaseUpload(upload.ReadAsync, [.. form["pageIds"].OfType<string>()], searchList, urls), ct);
        return taken.Match<(CaseTaken?, ProblemHttpResult?)>(t => (t, null), refusal => (null, CaseProblems.Refused(refusal, upload.Problem)));
    }

    // The JSON files are text, hashed as their UTF-8 encoding.
    private static async Task<(CaseTaken? Taken, ProblemHttpResult? Error)> CreateFromJsonAsync(HttpRequest request, CaseIntake intake, CancellationToken ct)
    {
        if (!request.HasJsonContentType())
            return (null, Problems.Of(Problems.InvalidRequest, "Send multipart/form-data or application/json.", ItemFix, new { parameter = "Content-Type" }));
        BatchItemRequest? item;
        try
        {
            item = await request.ReadFromJsonAsync<BatchItemRequest>(ct);
        }
        catch (JsonException e) when (RequestFields.Unknown(e, typeof(BatchItemRequest)) is { } unknown)
        {
            return (null, unknown);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (null, Problems.Of(Problems.InvalidRequest, "The body is not a JSON object with subjectRef, triggerEventId and files.", ItemFix, new { parameter = "body" }));
        }
        // The same rules as the multipart form: a missing or malformed ref is INVALID_REQUEST, an unreadable file UNSUPPORTED_FILE.
        var validation = CaseUploads.ValidateItem(item);
        if (item is null || validation.ReferenceErrorCount > 0 || !validation.HasFiles)
            return (null, Problems.Of(Problems.InvalidRequest, $"subjectRef and triggerEventId (up to {MaxRefLength} characters) and files are required.", ItemFix, [.. validation.Errors]));
        if (validation.Errors.Count > 0)
            return (null, Problems.Of(Problems.UnsupportedFile, "Some files cannot be read", FileFix, [.. validation.Errors]));
        var urls = PageUrls.Read(item.PageUrls);
        if (!urls.Taken) return (null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        return (await intake.CreateAsync(item, urls, ct)).Match<(CaseTaken?, ProblemHttpResult?)>(t => (t, null), refused => (null, CaseProblems.Pages(refused)));
    }

    private static JsonHttpResult<T> View<T>(T value, int status = StatusCodes.Status200OK) => TypedResults.Json(value, AmlJson.Options, statusCode: status);
}

/// <summary>The fields of the form: for the OpenAPI document and <see cref="RequestFields"/>, never bound.</summary>
internal sealed record CaseUploadForm(string SubjectRef, string TriggerEventId, IFormFileCollection Files, IReadOnlyList<string>? PageIds, bool? SearchList,
    IReadOnlyList<string>? PageUrls);

internal sealed record FindCasesRequest(string? SubjectRef, string? TriggerEventId, int? PageSize, string? PageToken);

/// <summary>As <see cref="CaseUploadForm"/>.</summary>
internal sealed record ReanalysisForm(IFormFileCollection Files, IReadOnlyList<string>? PageIds, bool? SearchList);
