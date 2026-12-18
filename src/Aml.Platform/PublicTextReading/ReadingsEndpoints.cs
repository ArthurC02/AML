using System.Globalization;
using System.Text.Json;
using Aml.Contracts.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

internal static class ReadingsEndpoints
{
    public const string Tag = "Readings";

    private const string Fix = "Send {\"items\": [{\"texts\": [\"…\"], \"names\": [\"…\"]}], \"asOf\": \"2026-12-01\"}: at least one item, each with at least one text, "
        + "no text over 5,242,880 characters, its names (possibly none), none of them blank, and, if given, one publication date per text (null where it has none), "
        + "each a real publication date (1990 or later), and an asOf of 1990 or later.";

    public static void MapReadings(this IEndpointRouteBuilder app)
    {
        var model = app.ServiceProvider.GetService<INewsModel>();
        app.MapPost("/v1/readings", async Task<Results<Ok<ReadTextResponse>, ProblemHttpResult>> (HttpRequest http, INewsStageReadings readings, CancellationToken ct) =>
        {
            var (request, refused) = await ReadBodyAsync(http, ct);
            if (refused is not null) return refused;
            if (Errors(request) is { Count: > 0 } errors)
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "Some items cannot be read.", Fix, [.. errors]);
            var requests = request!.Items!.Select((item, i) => new NewsStageRequest(i.ToString(CultureInfo.InvariantCulture), [.. item!.Texts!.Select(t => t!)],
                [.. item.Names!.Select(n => n!)], item.PublishedOn, item.DigestOnly == true)).ToList();
            var (read, digests) = await ReadAsync(requests, request.AsOf, readings, model, ct);
            return TypedResults.Ok(new ReadTextResponse(ReadTextResponse.CurrentSchemaVersion, [.. requests.Select(r => read[r.ReadingKey].Stage)], digests));
        })
        .Accepts<ReadTextRequest>("application/json")
        .WithSummary("Read the stage and the digests of the news attached to list Profiles and received-page persons: per item, in the items' order")
        .WithDescription("Each item is one Profile's attached news texts, in file order, the Profile's names, optionally each text's publication date (publishedOn, null where "
            + "it has none) and digestOnly (true: the item's stage is not read); the request may give the analysis date (asOf), which bounds a written year of an undated text. "
            + "Nothing else is sent: no key, no Profile, no Case, nothing of a customer. "
            + "The answer, with schemaVersion 2, gives in the items' order (the caller matches by position): readings, one stage reading per item, null for a digestOnly item: the "
            + "stage, its basis, the condition reason codes (STAGE_READERS_DISAGREE, STAGE_READER_NO_ANSWER, STAGE_NEWS_ITEMS_DIFFER, STAGE_SECOND_LOOK_CONFIRMED), each stage "
            + "reader's result when models are configured, and the Article 22 relevance facts; and digests, per item the digest reading of each text in the texts' order: the "
            + "people, the legal events and, when a news model is configured, its readout with its version. The caller cites and summarises each digest itself. "
            + "The items of one request are read as one analysis: the language model's single time budget is spent across them and its questions are asked "
            + "in item order. Answered synchronously; nothing of the request is kept, logged or traced but its request id; a news model that fails answers 500. No items, an item without a text, without "
            + "its names, with a blank name, with a text over 5,242,880 characters, with a publishedOn list of another length than its texts or with a publication date that is not a "
            + "real one (before 1990, a placeholder) is INVALID_REQUEST, errors[] naming the item by index, and so is an asOf before 1990; a body that is not readable JSON is INVALID_REQUEST with a fixed detail that quotes nothing of it, and a body that is not application/json is HTTP_ERROR (415).")
        .WithName("readText")
        .WithTags(Tag);
    }

    // Not bound by the framework, which logs a parser's message quoting the character it stopped at.
    private static async Task<(ReadTextRequest? Request, ProblemHttpResult? Refused)> ReadBodyAsync(HttpRequest http, CancellationToken ct)
    {
        if (!http.HasJsonContentType())
            return (null, ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                "Send the body as application/json.", new { parameter = "body", problem = "TYPE" }));
        try
        {
            return (await JsonSerializer.DeserializeAsync<ReadTextRequest>(http.Body, AmlJson.Options, ct), null);
        }
        catch (Exception e) when (e is JsonException or ArgumentOutOfRangeException) // a date its type cannot hold (month 13)
        {
            return (null, ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", Fix, new { parameter = "body", problem = "MALFORMED" }));
        }
    }

    // The digests are read while the stage readings are awaited; a cancelled request or a failed stage reading stops them.
    private static async Task<(IReadOnlyDictionary<string, NewsReading> Read, List<IReadOnlyList<NewsDigestReading>> Digests)> ReadAsync(
        List<NewsStageRequest> requests, DateOnly? asOf, INewsStageReadings readings, INewsModel? model, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = model is null ? null : new NewsModelMemo(model).Until(stop.Token);
        var digesting = Task.Run(() => requests.Select(r => (IReadOnlyList<NewsDigestReading>)[.. r.Texts.Select((text, t) =>
        {
            stop.Token.ThrowIfCancellationRequested();
            return NewsDigests.ReadDigest(text, r.Names, reader, r.PublishedOn?[t], asOf);
        })]).ToList(), CancellationToken.None);
        IReadOnlyDictionary<string, NewsReading> read;
        try
        {
            read = await readings.ReadAsync(requests, asOf ?? default, ct);
        }
        catch
        {
            await stop.CancelAsync();
            await ((Task)digesting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        return (read, await digesting);
    }

    // Never a value of the request.
    private static List<object> Errors(ReadTextRequest? request)
    {
        if (request?.Items is not { Count: > 0 } items) return [new { parameter = "items", problem = "MISSING" }];
        var errors = items.SelectMany(ItemErrors).ToList();
        if (request.AsOf is { Year: < PartialDate.EarliestPublication }) errors.Add(new { parameter = "asOf", problem = "RANGE" });
        return errors;
    }

    private static List<object> ItemErrors(ReadTextItem? item, int i)
    {
        if (item is null) return [new { item = i, parameter = "item", problem = "MISSING" }];
        var errors = new List<object>();
        if (item.Texts is not { Count: > 0 } texts || texts.Any(t => t is null)) errors.Add(new { item = i, parameter = "texts", problem = "MISSING" });
        else if (texts.Any(t => t!.Length > HostSetup.MaxFileBytes)) errors.Add(new { item = i, parameter = "texts", problem = "SIZE" });
        if (item.Names is not { } names || names.Any(string.IsNullOrWhiteSpace)) errors.Add(new { item = i, parameter = "names", problem = "MISSING" });
        if (item.PublishedOn is { } dates && dates.Count != (item.Texts?.Count ?? 0)) errors.Add(new { item = i, parameter = "publishedOn", problem = "COUNT" });
        // A date the bank would never send (it drops them) is refused, not read.
        else if (item.PublishedOn?.Any(d => d is { } x && !x.IsRealPublicationDate()) == true) errors.Add(new { item = i, parameter = "publishedOn", problem = "RANGE" });
        return errors;
    }
}
