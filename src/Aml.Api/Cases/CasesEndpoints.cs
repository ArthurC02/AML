using System.Text.Json;
using Aml.Api.Host;
using Aml.Contracts.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PartiesAndLists;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;
using static Aml.Api.Cases.CaseUploads;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.Cases;

internal static class CasesEndpoints
{
    public static void MapCases(this IEndpointRouteBuilder app)
    {
        var cases = app.MapGroup("/api/cases").DisableAntiforgery(); // token-based API, no cookies

        cases.MapPost("/", async Task<Results<JsonHttpResult<CaseSummary>, ProblemHttpResult>> (HttpRequest request, CaseService service, StoredCases stored, IReceivedPages pages,
            CasePagesService casePages, ListService lists, CancellationToken ct) =>
        {
            var (item, input, contents, error) = request.HasFormContentType ? await ReadFormAsync(request, pages, casePages, lists, ct) : await ReadJsonAsync(request, pages, casePages, lists, ct);
            if (input is null) return error!;
            var (c, inserted) = await service.CreateOrGetAsync(item!.SubjectRef, new TriggerEventId(item.TriggerEventId), input, ct, contents);
            // The pages still being read go to the Case's job; a Case that already existed is asked of its stored input.
            if (item.PageUrls is { Count: > 0 }) await casePages.QueueAsync(c.CaseId, inserted ? contents : null, ct);
            var summary = (await stored.GetSummaryAsync(c.CaseId, ct))! with
            {
                PageUrls = inserted ? CasePagesService.Counts(contents!) : null,
                PageReading = await casePages.JobAsync(c.CaseId, ct),
            };
            if (!inserted) return View(summary);
            request.HttpContext.Response.Headers.Location = $"/api/cases/{c.CaseId}";
            return View(summary, StatusCodes.Status201Created);
        })
        .AddOpenApiOperationTransformer(async (op, ctx, ct) => op.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["multipart/form-data"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(typeof(CaseUploadForm), cancellationToken: ct) },
                ["application/json"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(typeof(BatchItemRequest), cancellationToken: ct) },
            },
        })
        .Produces<CaseSummary>(StatusCodes.Status201Created)
        .Produces<CaseSummary>()
        .WithSummary("Create a Case from the export files and run the first analysis; 201 when created, 200 when it already existed")
        .WithDescription("Send multipart form fields subjectRef, triggerEventId and files (案件資訊*.txt, 名單資料_<id>.txt, the customer or related-party files and any 新聞資訊_<id>.txt or 新聞資訊<n>_<id>.txt, or the same pages as HTML), or JSON {subjectRef, triggerEventId, files: {name: text}} as one batch item. pageIds (a repeated form field, or a JSON array) names received pages (POST /api/pages) to screen the subject against as well: each person on a page whose name is EXACT against the subject's becomes a hit with profileKey WEB:<pageId>-<n> (retrieval mode SOURCE_PAGE); every person is listed in the revision's pages, candidate or not. The page version used is kept with the Case's input, so a re-analysis reads the same text. A page still PENDING is PAGE_NOT_READY (409); an unknown, REFUSED or FAILED page is PAGE_UNUSABLE (400). pageUrls (a repeated form field, or a JSON array, at most 500) gives the URLs of pages to screen the subject against without waiting for them: all are submitted in one call as POST /api/pages submits them, each page already READ is pinned in the first revision as a pageIds page is, and the Case is analysed at once; the pages still being read are pinned by the Case's PIN_CASE_PAGES job once they settle (or CasePages:MaxWaitMinutes has passed), as one new revision. A URL that breaks a rule, or more than 500, refuses the request with 400 INVALID_REQUEST, errors[] giving each URL's index and the rule, never the URL. The answer's pageUrls counts the pages pinned, still being read and not read; pageReading is the Case's job (status PENDING or RUNNING while pages are being read); each URL's outcome is the revision's result.requestedPages (page id, status, use). searchList=true (a form field, or a JSON boolean) also searches the list database for the subject: every Profile holding the subject's document, or with an alias whose name key or whole-name reading equals one of the subject's names, becomes a hit (retrieval mode INDEX_SEARCH), at most 100, the rest listed as not evaluated; the candidates found and each one's Profile text are kept with the Case's input (名單搜尋.json, 名單資料_<id>.txt; the bank's file of a candidate-table row wins; a Profile or news file for a Profile outside the table is INPUT_UNREADABLE, NOT_IN_CASE_TABLE), so a re-analysis screens the same candidates. A 名單資料_<id> file whose body declares another Profile_ID is INPUT_UNREADABLE, PROFILE_ID_MISMATCH. With searchList, a list still being imported answers 503 LIST_CHANGING with Retry-After; the same request can be sent again. With Platform:Url set, a public-data platform that cannot read the attached news or answer for a named page (unreachable, past its timeout, a server error) answers 503 PLATFORM_UNAVAILABLE and writes no revision; the same request can be sent again. The Case information and subject files stay required. One Case per alert (trigger event and subject): repeating the same triggerEventId and subjectRef returns the existing Case with 200; a Case whose first analysis failed has no revision yet and is still being created, so the request that writes its first revision answers 201 with Location. Returns the Case summary with links to its hits and its full revision. Example: GC-03 gives result REVIEW with one hit, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithExample(Examples.CaseSummary, "201", "200")
        .WithName("createCase")
        .WithTags(Tags.Cases);

        cases.MapPost("/{caseId}/analyses", async Task<Results<JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> (
            string caseId, IFormFileCollection files, HttpRequest request, CaseService service, StoredCases stored, IReceivedPages pages, ListService lists,
            CancellationToken ct) =>
        {
            var form = await request.ReadFormAsync(ct);
            if (SearchListField(form, out var searchList) is { } searchError) return searchError;
            var (pinned, pageError) = await PinAsync(pages, [.. form["pageIds"].OfType<string>()], ct);
            if (pinned is null) return pageError!;
            var (input, contents, error) = await ReadUploadAsync(files, pinned.Files, searchList ? lists : null, ct);
            if (input is null) return error!;
            var c = await service.ReanalyzeAsync(new CaseId(caseId), input, ct, contents);
            return c is null ? TypedResults.NotFound() : View((await stored.GetSummaryAsync(c.CaseId, ct))!);
        })
        .AddOpenApiOperationTransformer(async (op, ctx, ct) => op.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["multipart/form-data"] = new() { Schema = await ctx.GetOrCreateSchemaAsync(typeof(ReanalysisForm), cancellationToken: ct) },
            },
        })
        .Produces<CaseSummary>()
        .WithSummary("Run a new analysis revision with updated input files; returns the Case summary")
        .WithDescription("Send the full set of export files again, as multipart, as for POST /api/cases, when the bank files of an existing Case changed, with pageIds again for every received page the revision is to use: a page is read as it is stored now, so a page fetched again since the last revision is used only here. searchList=true searches the list database again as it is now, as for POST /api/cases; without it the revision has no list search; a list still being imported answers 503 LIST_CHANGING with Retry-After. With Platform:Url set, a public-data platform that cannot read the attached news answers 503 PLATFORM_UNAVAILABLE and writes no revision. A revision that is not complete does not replace the effective result.")
        .WithName("reanalyzeCase")
        .WithTags(Tags.Cases);

        cases.MapGet("/", async Task<Results<JsonHttpResult<CasePage>, ProblemHttpResult>> (
            string? subjectRef, string? triggerEventId, int? pageSize, string? pageToken, StoredCases stored, CancellationToken ct) =>
        {
            if (string.IsNullOrEmpty(subjectRef) && string.IsNullOrEmpty(triggerEventId))
                return Problems.Of(Problems.InvalidRequest, "Give subjectRef, triggerEventId or both.", "Add ?subjectRef= or ?triggerEventId=.", new { parameter = "subjectRef" });
            if (Problems.Paging(pageSize, pageToken, out var size, out var after) is { } paging) return paging;
            return View(await stored.SearchAsync(NullIfEmpty(subjectRef), NullIfEmpty(triggerEventId) is { } trigger ? new TriggerEventId(trigger) : null, size, after, ct));
        })
        .Produces<CasePage>()
        .WithSummary("Find Cases by subject and/or trigger event, oldest first, one page at a time")
        .WithDescription("Give subjectRef, triggerEventId or both. Returns one page of Cases and nextPageToken when more follow; pass it back as pageToken.")
        .WithName("findCases")
        .WithTags(Tags.Cases);

        cases.MapGet("/{caseId}", async Task<Results<JsonHttpResult<CaseDetail>, JsonHttpResult<CaseSummary>, NotFound, ProblemHttpResult>> (
            string caseId, string? view, StoredCases stored, CasePagesService casePages, CancellationToken ct) =>
        {
            if (view is not (null or "full" or "summary"))
                return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=full or view=summary.", new { parameter = "view" });
            // The job before the Case: a job read as done has written its revision, which the Case read after it holds.
            var id = new CaseId(caseId);
            var job = await casePages.JobAsync(id, ct);
            if (view == "summary")
                return await stored.GetSummaryAsync(id, ct) is { } s ? View(s with { PageReading = job }) : TypedResults.NotFound();
            return await stored.GetDetailAsync(id, ct) is { } d ? View(d with { PageReading = job }) : TypedResults.NotFound();
        })
        .Produces<CaseDetail>()
        .WithOkOneOfByView(nameof(CaseDetail), nameof(CaseSummary))
        .WithSummary("One Case: view=full (default) with the full record of its effective revision, view=summary with the result, a conclusion and one line per hit")
        .WithDescription("view=full returns the Case and the full record of its effective revision: result, explanation, lineage and data quality, with identifier values. Both views give pageReading, the Case's PIN_CASE_PAGES job, when it was given pageUrls still being read. view=summary holds no identifier values and, of personal data, only names; hits are ordered by review priority, at most 10 are listed and the rest counted in omitted. Example (view=summary): GC-03 gives result REVIEW with one hit, DJ:90000031, identityDecision PROBABLE_MATCH.")
        .WithViewExample(Examples.CaseSummary, "summary")
        .WithName("getCase")
        .WithTags(Tags.Cases);

        cases.MapGet("/{caseId}/hits/{hit:int}", async Task<Results<JsonHttpResult<HitExplanation>, JsonHttpResult<HitSummary>, NotFound, ProblemHttpResult>> (
            string caseId, int hit, string? view, int? revision, StoredCases stored, CancellationToken ct) =>
        {
            if (view is not (null or "detail" or "summary"))
                return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=detail or view=summary.", new { parameter = "view" });
            var id = new CaseId(caseId);
            if (await stored.GetHitAsync(id, hit, revision, ct) is not var (rev, h)) return TypedResults.NotFound();
            return view == "summary" ? View(CaseViews.Hit(id, rev, h)) : View(h);
        })
        .Produces<HitSummary>()
        .WithOkOneOfByView(nameof(HitExplanation), nameof(HitSummary))
        .WithSummary("One hit of the effective revision (or ?revision=): view=detail (default) with the full explanation, view=summary without compared values")
        .WithDescription("view=detail returns the hit explanation with the compared subject and Profile values. view=summary gives the decisive evidence, reason codes and wouldChangeIf without values. wouldChangeIf names the stage 3 row a comparable document or full DOB would move the identity decision to; it never states an external result. Codes are explained at /api/codes/{code}. Example (view=summary): GC-03 hit 1 has sourceConditions [OFFICIAL_WANTED_LIST], identityDecision PROBABLE_MATCH at stage 3 row 4 and pairResult REVIEW.")
        .WithViewExample(Examples.HitSummary, "summary")
        .WithName("getHit")
        .WithTags(Tags.Cases);

        cases.MapCaseCandidates();

        cases.MapGet("/{caseId}/revisions", async Task<Results<JsonHttpResult<IReadOnlyList<RevisionLine>>, NotFound>> (string caseId, StoredCases stored, CancellationToken ct) =>
            await stored.GetRevisionsAsync(new CaseId(caseId), ct) is { } list ? View(list) : TypedResults.NotFound())
        .Produces<IReadOnlyList<RevisionLine>>()
        .WithSummary("Every analysis revision: time, result, whether it is effective and how many changes it made")
        .WithDescription("The analysis history of a Case and which revision is effective.")
        .WithName("listRevisions")
        .WithTags(Tags.Cases);

        cases.MapGet("/{caseId}/revisions/{revision:int}", async Task<Results<JsonHttpResult<AnalysisRecord>, NotFound>> (string caseId, int revision, StoredCases stored, CancellationToken ct) =>
            await stored.GetAnalysisAsync(new CaseId(caseId), revision, ct) is { } a ? View(a) : TypedResults.NotFound())
        .Produces<AnalysisRecord>()
        .WithSummary("The full record of one revision: result, explanation, lineage and data quality")
        .WithDescription("The audit record: nothing is left out, so it holds identifier values. Lineage gives the input file hashes, the Profile versions and the rule versions. Field meanings are in /api/schemas/revision, codes at /api/codes/{code}.")
        .WithName("getRevision")
        .WithTags(Tags.Cases);

        cases.MapCaseReport(app);
    }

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

    private static async Task<(BatchItemRequest? Item, CaseInput? Input, IReadOnlyDictionary<string, string>? Contents, ProblemHttpResult? Error)> ReadFormAsync(HttpRequest request, IReceivedPages pages,
        CasePagesService casePages, ListService lists, CancellationToken ct)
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
            return (null, null, null, Problems.Of(Problems.InvalidRequest, "The body is not a readable multipart form.", ItemFix, new { parameter = "body" }));
        }
        var (subjectRef, triggerEventId) = (form["subjectRef"].ToString(), form["triggerEventId"].ToString());
        var refErrors = RefErrors(subjectRef, triggerEventId);
        refErrors.AddRange(RefParameters.Where(p => form[p].Count > 1).Select(p => (object)new { parameter = p, problem = "REPEATED" }));
        if (refErrors.Count > 0)
            return (null, null, null, Problems.Of(Problems.InvalidRequest, $"subjectRef and triggerEventId are required, once each, up to {MaxRefLength} characters.", ItemFix, [.. refErrors]));
        if (SearchListField(form, out var searchList) is { } searchError) return (null, null, null, searchError);
        var pageIds = form["pageIds"].OfType<string>().ToList();
        IReadOnlyList<string?> pageUrls = form["pageUrls"].ToArray();
        var urls = PageUrls.Read(pageUrls);
        if (!urls.Taken) return (null, null, null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        var (pinned, pageError) = await PinAsync(pages, pageIds, ct);
        if (pinned is null) return (null, null, null, pageError);
        var (input, contents, error) = await ReadUploadAsync(form.Files, pinned.Files, searchList ? lists : null, ct, casePages, urls);
        return (new BatchItemRequest(subjectRef, triggerEventId, contents ?? [], pageIds, searchList, pageUrls), input, contents, error);
    }

    // The JSON files are text, hashed as their UTF-8 encoding.
    private static async Task<(BatchItemRequest? Item, CaseInput? Input, IReadOnlyDictionary<string, string>? Contents, ProblemHttpResult? Error)> ReadJsonAsync(HttpRequest request, IReceivedPages pages,
        CasePagesService casePages, ListService lists, CancellationToken ct)
    {
        if (!request.HasJsonContentType())
            return (null, null, null, Problems.Of(Problems.InvalidRequest, "Send multipart/form-data or application/json.", ItemFix, new { parameter = "Content-Type" }));
        BatchItemRequest? item;
        try
        {
            item = await request.ReadFromJsonAsync<BatchItemRequest>(ct);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return (null, null, null, Problems.Of(Problems.InvalidRequest, "The body is not a JSON object with subjectRef, triggerEventId and files.", ItemFix, new { parameter = "body" }));
        }
        // The same rules as the multipart form: a missing or malformed ref is INVALID_REQUEST, an unreadable file UNSUPPORTED_FILE.
        var validation = CaseUploads.ValidateItem(item);
        if (item is null || validation.ReferenceErrorCount > 0 || !validation.HasFiles)
            return (null, null, null, Problems.Of(Problems.InvalidRequest, $"subjectRef and triggerEventId (up to {MaxRefLength} characters) and files are required.", ItemFix, [.. validation.Errors]));
        if (validation.Errors.Count > 0)
            return (null, null, null, Problems.Of(Problems.UnsupportedFile, "Some files cannot be read", FileFix, [.. validation.Errors]));
        var urls = PageUrls.Read(item.PageUrls);
        if (!urls.Taken) return (null, null, null, CaseProblems.PageUrlsRefused(CaseProblems.PageUrlErrors(urls)));
        var (pinned, pageError) = await PinAsync(pages, item.PageIds, ct);
        if (pinned is null) return (null, null, null, pageError);
        var files = pinned.Join(item.Files, item.PageIds);
        var (searched, read) = item.SearchList ? await SearchListAsync(files, lists, ct) : (files, TxtCaseReader.ReadFiles(files));
        var (all, input) = await ReceiveUrlsAsync(casePages, urls, searched, read, ct);
        return (item with { Files = all }, input, all, null);
    }

    private static JsonHttpResult<T> View<T>(T value, int status = StatusCodes.Status200OK) => TypedResults.Json(value, AmlJson.Options, statusCode: status);
}

/// <summary>OpenAPI description only.</summary>
internal sealed record CaseUploadForm(string SubjectRef, string TriggerEventId, IFormFileCollection Files, IReadOnlyList<string>? PageIds, bool? SearchList,
    IReadOnlyList<string>? PageUrls);

/// <summary>OpenAPI description only.</summary>
internal sealed record ReanalysisForm(IFormFileCollection Files, IReadOnlyList<string>? PageIds, bool? SearchList);
