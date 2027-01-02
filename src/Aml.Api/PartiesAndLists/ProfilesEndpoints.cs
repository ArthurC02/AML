using Aml.Api.Host;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Hosting.Host;
using Aml.Services.PartiesAndLists;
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
        .WithSummary(ProfilesEndpointWords.SearchSummary)
        .WithDescription(ProfilesEndpointWords.SearchDescription)
        .WithName("searchProfiles")
        .WithTags(Tags.Profiles)
        .ProducesProblems(400, 408, 413, 415, 503);
        profiles.MapGetProfile();
    }

    private static void MapImportProfiles(this RouteGroupBuilder profiles) =>
        profiles.MapPost("/import", ImportProfilesAsync)
        .WithSummary(ProfilesEndpointWords.ImportSummary)
        .WithDescription(ProfilesEndpointWords.ImportDescription)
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
        .WithSummary(ProfilesEndpointWords.GetSummary)
        .WithDescription(ProfilesEndpointWords.GetDescription)
        .WithName("getProfile")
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

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Route handler: its parameters are bound from the request")]
    private static async Task<Results<Ok<ProfileSummary>, Ok<ProfileView>, NotFound, ProblemHttpResult>> GetProfileAsync(
        string profileId, int? version, string? view, ListService service, CancellationToken ct)
    {
        if (Problems.View(view, whole: "full") is { } unknown) return unknown;
        if (await service.GetProfileAsync(ProfileKey.Of(profileId).Id, version, ct) is not { } p) return TypedResults.NotFound();
        return view == "summary" ? TypedResults.Ok(ProfileSummary.Of(p)) : TypedResults.Ok(p);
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
