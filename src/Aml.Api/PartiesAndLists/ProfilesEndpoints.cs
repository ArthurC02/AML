using Aml.Api.Host;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.PartiesAndLists;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;
using static Aml.Api.Host.Uploads;

namespace Aml.Api.PartiesAndLists;

/// <summary>Routes take the Profile ID; responses add the profileKey (DJ:&lt;id&gt;).</summary>
internal static class ProfilesEndpoints
{
    public const int DefaultTop = 10;
    public const int MaxTop = 100;

    public static void MapProfiles(this IEndpointRouteBuilder app)
    {
        var profiles = app.MapGroup("/api/profiles").DisableAntiforgery();

        profiles.MapPost("/import", ImportProfilesAsync)
        .WithSummary("Capture Profiles into the list database")
        .WithDescription("Upload 名單資料_<id>.txt (or .html). An unchanged file keeps its version; a changed one becomes a new version and the old one is kept. No existing Case changes. A file whose name and Profile_ID differ, or one Profile in two formats, is rejected. A Case's own files are sent with POST /api/cases.")
        .WithName("importProfiles")
        .WithTags(Tags.Profiles);

        profiles.MapGet("/search", SearchProfilesAsync)
        .WithSummary("Search the list database by name (INDEX_SEARCH)")
        .WithDescription("Counted by Profile, not alias row; exact alias matches come first, then whole-name reading matches, and neither is cut. The score ranks candidates only; it is never an identity probability. A list still being imported answers 503 LIST_CHANGING with Retry-After.")
        .WithName("searchProfiles")
        .WithTags(Tags.Profiles);

        profiles.MapGet("/merges", ListProfileMergesAsync)
        .WithSummary("Profiles that describe the same person: shared document key or recorded source link, never name similarity")
        .WithDescription("Groups list each accepted merge as an edge with its basis; a would-be group with a DOB or gender conflict, or over ten Profiles, merges nothing and its links are listed under rejected. Merges never come from name similarity.")
        .WithName("listProfileMerges")
        .WithTags(Tags.Profiles);

        profiles.MapGet("/{profileId}", GetProfileAsync)
        .Produces<ProfileSummary>()
        .WithOkOneOfProfileViews()
        .WithSummary("One captured Profile (DIRECT_REFERENCE): view=full (default) as read, view=summary without identifier values; the latest version, or ?version=; the ID may carry the DJ: prefix")
        .WithDescription("view=full returns the Profile as read, with dates of birth, documents, addresses and sources. view=summary gives who a Profile is and why it is listed: names, gender, citizenship, categories, roles and the official-list entry. Both carry the version, latest version and content hash.")
        .WithName("getProfile")
        .WithTags(Tags.Profiles);

        profiles.MapGet("/{profileId}/versions", ListProfileVersionsAsync)
        .WithSummary("Every captured version of one Profile, with its content hash")
        .WithDescription("When a Profile changed; the content of a version is at GET /api/profiles/{profileId}?version=.")
        .WithName("listProfileVersions")
        .WithTags(Tags.Profiles);
    }

    private static async Task<Results<Ok<ImportReport>, ProblemHttpResult>> ImportProfilesAsync(IFormFileCollection files, ListService service, CancellationToken ct)
    {
        var (bytes, error) = await ReadBytesAsync(files, ct);
        if (bytes is null) return error!;
        var (contents, fallback) = DecodeAll(bytes);
        return TypedResults.Ok(await service.ImportAsync(contents, ct, fallback));
    }

    private static async Task<Results<Ok<IReadOnlyList<RetrievedCandidate>>, ProblemHttpResult>> SearchProfilesAsync(string? name, int? top, ListService service, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Problems.Of(Problems.InvalidRequest, "name is required.", "Add ?name= with the name to search for.", new { parameter = "name" });
        if (ListProblems.Top(top) is { } invalid) return invalid;
        return TypedResults.Ok(await service.SearchAsync(name, top ?? DefaultTop, ct));
    }

    private static async Task<Ok<MergeResult>> ListProfileMergesAsync(ListService service, CancellationToken ct) => TypedResults.Ok(await service.MergesAsync(ct));

    private static async Task<Results<Ok<ProfileSummary>, Ok<ProfileView>, NotFound, ProblemHttpResult>> GetProfileAsync(
        string profileId, int? version, string? view, ListService service, CancellationToken ct)
    {
        if (view is not (null or "full" or "summary"))
            return Problems.Of(Problems.InvalidRequest, $"Unknown view '{view}'.", "Send view=full or view=summary.", new { parameter = "view" });
        if (await service.GetProfileAsync(ProfileKey.Of(profileId).Id, version, ct) is not { } p) return TypedResults.NotFound();
        return view == "summary" ? TypedResults.Ok(ProfileSummary.Of(p)) : TypedResults.Ok(p);
    }

    private static async Task<Results<Ok<IReadOnlyList<ProfileVersionResponse>>, NotFound>> ListProfileVersionsAsync(string profileId, ListService service, CancellationToken ct) =>
        await service.HistoryAsync(ProfileKey.Of(profileId).Id, ct) is { Count: > 0 } history
            ? TypedResults.Ok<IReadOnlyList<ProfileVersionResponse>>(history.Select(v => new ProfileVersionResponse(v.ProfileId, ProfileKey.Of(v.ProfileId), v.Version, v.ContentHash, v.CapturedAt)).ToList())
            : TypedResults.NotFound();

    // ProfileView is registered here so its profile refers to the SourceProfile component; ContractTests fails if a reference dangles.
    private static RouteHandlerBuilder WithOkOneOfProfileViews(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(async (op, ctx, ct) =>
        {
            var full = (OpenApiSchema)await ctx.GetOrCreateSchemaAsync(typeof(ProfileView), cancellationToken: ct);
            full.Properties!["profile"] = new OpenApiSchemaReference(nameof(SourceProfile), ctx.Document);
            ctx.Document!.AddComponent(nameof(ProfileView), full);
            op.Responses!["200"].Content!["application/json"].Schema = new OpenApiSchema
            {
                OneOf = [new OpenApiSchemaReference(nameof(ProfileView), ctx.Document), new OpenApiSchemaReference(nameof(ProfileSummary), ctx.Document)],
            };
        });
}

internal sealed record ProfileVersionResponse(ProfileId ProfileId, ProfileKey ProfileKey, int Version, string ContentHash, DateTimeOffset CapturedAt);
