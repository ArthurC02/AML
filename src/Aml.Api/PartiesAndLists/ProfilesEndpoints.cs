using Aml.Api.Host;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.PartiesAndLists;

internal static class ProfilesEndpoints
{
    public const int DefaultTop = 10;
    public const int MaxTop = 100;

    public static void MapProfiles(this IEndpointRouteBuilder app)
    {
        var profiles = app.MapGroup("/profiles").DisableAntiforgery();
        profiles.MapImportProfiles();
        profiles.MapPost("/search", SearchProfilesAsync)
        .WithSummary("Search the list database by name (INDEX_SEARCH)")
        .WithDescription("Send JSON {name, top}: the name travels in the body because URLs are logged; top is 1 to 100, 10 when left out. Counted by Profile, not alias row; exact alias matches come first, then whole-name reading matches, and neither is cut. The score ranks candidates only; it is never an identity probability. A list still being imported answers 503 LIST_CHANGING with Retry-After.")
        .WithName("searchProfiles")
        .WithTags(Tags.Profiles)
        .ProducesProblems(400, 408, 413, 415, 503);
        profiles.MapGet("/merges", ListProfileMergesAsync)
        .WithSummary("Profiles that describe the same person: shared document key or recorded source link, never name similarity")
        .WithDescription("Groups list each accepted merge as an edge with its basis; a would-be group with a DOB or gender conflict, or over ten Profiles, merges nothing and its links are listed under rejected. Merges never come from name similarity.")
        .WithName("listProfileMerges")
        .WithTags(Tags.Profiles);
        profiles.MapGetProfile();
        profiles.MapListProfileVersions();
    }

    private static void MapImportProfiles(this RouteGroupBuilder profiles) =>
        profiles.MapPost("/import", ImportProfilesAsync)
        .WithSummary("Capture Profiles into the list database")
        .WithDescription("Upload 名單資料_<id>.txt (or .html). An unchanged file keeps its version; a changed one becomes a new version and the old one is kept. No existing Case changes. A file whose name and Profile_ID differ, or one Profile in two formats, is rejected. A Case's own files are sent with POST /api/v1/cases.")
        .WithName("importProfiles")
        .WithTags(Tags.Profiles)
        .AddOpenApiOperationTransformer((op, _, _) =>
        {
            ((OpenApiSchema)op.RequestBody!.Content!["multipart/form-data"].Schema!).AdditionalPropertiesAllowed = false;
            return Task.CompletedTask;
        })
        .ProducesProblems(400, 408, 413, 415);

    private static void MapGetProfile(this RouteGroupBuilder profiles) =>
        profiles.MapGet("/{profileId}", GetProfileAsync)
        .Produces<ProfileSummary>()
        .WithOkOneOfProfileViews()
        .WithSummary("One captured Profile:view=full (default) as read, view=summary without identifier values; the latest version, or ?version=; the ID may carry the DJ: prefix")
        .WithDescription("view=full returns the Profile as read, with dates of birth, documents, addresses and sources. view=summary gives who a Profile is and why it is listed: names, gender, citizenship, categories, roles and the official-list entry. Both carry the version, latest version and content hash.")
        .WithName("getProfile")
        .WithTags(Tags.Profiles)
        .ProducesProblems(400, 404);

    private static void MapListProfileVersions(this RouteGroupBuilder profiles) =>
        profiles.MapGet("/{profileId}/versions", ListProfileVersionsAsync)
        .WithSummary("The captured versions of one Profile, oldest first, each with its content hash")
        .WithDescription("When a Profile changed, pageSize versions at a time (1 to 100, 20 when left out). Send the last version number as after for the next ones; fewer than pageSize means there are no more. The content of a version is at GET /api/v1/profiles/{profileId}?version=.")
        .WithName("listProfileVersions")
        .WithTags(Tags.Profiles)
        .ProducesProblems(400, 404);

    private static async Task<Results<Ok<ImportReport>, ProblemHttpResult>> ImportProfilesAsync(IFormFileCollection files, HttpRequest request, ListService service, CancellationToken ct)
    {
        if (RequestFields.Unknown<ProfileUploadForm>(await request.ReadFormAsync(ct)) is { } unknown) return unknown;
        var (bytes, error) = await ReadBytesAsync(files, ct);
        if (bytes is null) return error!;
        var (contents, fallback) = DecodeAll(bytes);
        return TypedResults.Ok(await service.ImportAsync(contents, ct, fallback));
    }

    private static async Task<Results<Ok<IReadOnlyList<RetrievedProfile>>, ProblemHttpResult>> SearchProfilesAsync(SearchProfilesRequest request, ListService service, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            return ProblemResponses.Invalid("name is required.", "Send {\"name\": \"…\"} with the name to search for.", new { parameter = "name" });
        if (ListProblems.Top(request.Top) is { } invalid) return invalid;
        var index = await service.CurrentIndexAsync(ct);
        return TypedResults.Ok(index.Profiles.Search(request.Name, request.Top ?? DefaultTop));
    }

    private static async Task<Ok<MergeResult>> ListProfileMergesAsync(ListService service, CancellationToken ct) => TypedResults.Ok(await service.MergesAsync(ct));

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<ProfileSummary>, Ok<ProfileView>, NotFound, ProblemHttpResult>> GetProfileAsync(
        string profileId, int? version, string? view, ListService service, CancellationToken ct)
    {
        if (Problems.View(view, whole: "full") is { } unknown) return unknown;
        if (await service.GetProfileAsync(ProfileKey.Of(profileId).Id, version, ct) is not { } p) return TypedResults.NotFound();
        return view == "summary" ? TypedResults.Ok(ProfileSummary.Of(p)) : TypedResults.Ok(p);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<IReadOnlyList<ProfileVersionResponse>>, NotFound, ProblemHttpResult>> ListProfileVersionsAsync(
        string profileId, string? after, int? pageSize, IListStore lists, CancellationToken ct)
    {
        if (Problems.Numbered(after, pageSize, out var page) is { } paging) return paging;
        var key = ProfileKey.Of(profileId);
        var versions = await lists.VersionsAsync(key.Id, page, ct);
        if (versions.Count == 0 && await lists.GetAsync(key.Id, null, ct) is null) return TypedResults.NotFound();
        return TypedResults.Ok<IReadOnlyList<ProfileVersionResponse>>([.. versions.Select(v => new ProfileVersionResponse(key.Id, key, v.Version, v.ContentHash, v.CapturedAt))]);
    }

    private static RouteHandlerBuilder WithOkOneOfProfileViews(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(async (op, ctx, ct) =>
        {
            var full = await ctx.GetOrCreateSchemaAsync(typeof(ProfileView), cancellationToken: ct);
            full.Properties!["profile"] = new OpenApiSchemaReference(nameof(SourceProfile), ctx.Document);
            ctx.Document!.AddComponent(nameof(ProfileView), full);
            op.Responses!["200"].Content!["application/json"].Schema = new OpenApiSchema
            {
                OneOf = [new OpenApiSchemaReference(nameof(ProfileView), ctx.Document), new OpenApiSchemaReference(nameof(ProfileSummary), ctx.Document)],
            };
        });
}

internal sealed record ProfileUploadForm(IFormFileCollection Files);

internal sealed record SearchProfilesRequest(string? Name, int? Top);

internal sealed record ProfileVersionResponse(ProfileId ProfileId, ProfileKey ProfileKey, int Version, string ContentHash, DateTimeOffset CapturedAt);
