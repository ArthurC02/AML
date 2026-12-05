using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Screening;
using Aml.Hosting;
using Aml.Infra.Platform;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform;

internal static class ReadingsEndpoints
{
    public const string Tag = "Readings";

    private const string Fix = "Send {\"items\": [{\"texts\": [\"…\"], \"names\": [\"…\"]}]}: at least one item, each with at least one text, "
        + "no text over 5,242,880 characters, and its names (possibly none), none of them blank.";

    public static void MapReadings(this IEndpointRouteBuilder app) =>
        app.MapPost("/v1/readings", async Task<Results<Ok<ReadTextResponse>, ProblemHttpResult>> (HttpRequest http, INewsStageReadings readings, CancellationToken ct) =>
        {
            // Read here, not bound by the framework: a parser's message names the character it stopped at and its path, and
            // the framework logs it with the exception. An unreadable body gets a fixed answer, and nothing of it is logged.
            if (!http.HasJsonContentType())
                return ProblemResponses.Of(StatusCodes.Status415UnsupportedMediaType, ProblemResponses.HttpError, "The body is not JSON.",
                    "Send the body as application/json.", new { parameter = "body", problem = "TYPE" });
            ReadTextRequest? request;
            try
            {
                request = await JsonSerializer.DeserializeAsync<ReadTextRequest>(http.Body, CaseJson.Options, ct);
            }
            catch (JsonException)
            {
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "The body is not readable JSON.", Fix, new { parameter = "body", problem = "MALFORMED" });
            }
            if (Errors(request) is { Count: > 0 } errors)
                return ProblemResponses.Of(ProblemResponses.InvalidRequest, "Some items cannot be read.", Fix, [.. errors]);
            var requests = request!.Items!.Select((item, i) => new NewsStageRequest(i.ToString(CultureInfo.InvariantCulture), [.. item!.Texts!.Select(t => t!)],
                [.. item.Names!.Select(n => n!)])).ToList();
            var read = await readings.ReadAsync(requests, ct);
            return TypedResults.Ok(new ReadTextResponse(ReadTextResponse.CurrentSchemaVersion, [.. requests.Select(r => read[r.Key])]));
        })
        .Accepts<ReadTextRequest>("application/json")
        .WithSummary("Read the stage of the news attached to list Profiles: one reading per item, in the items' order")
        .WithDescription("Each item is one list Profile's attached news texts, in file order, and the Profile's names; nothing else is sent: no key, no Profile, no Case, nothing of a customer. "
            + "The answer gives one stage reading per item, in the items' order (the caller matches by position), with schemaVersion 1: the stage, its basis, the condition reason codes "
            + "(STAGE_READERS_DISAGREE, STAGE_READER_NO_ANSWER, STAGE_NEWS_ITEMS_DIFFER, STAGE_SECOND_LOOK_CONFIRMED), each stage reader's result when models are configured, and the "
            + "Article 22 relevance facts. The items of one request are read as one analysis: the language model's single time budget is spent across them and its questions are asked "
            + "in item order. Answered synchronously; nothing of the request is kept, logged or traced. No items, an item without a text, without its names, with a blank name or with "
            + "a text over 5,242,880 characters is INVALID_REQUEST, errors[] naming the item by index; a body that is not readable JSON is INVALID_REQUEST with a fixed detail that "
            + "quotes nothing of it, and a body that is not application/json is HTTP_ERROR (415).")
        .WithName("readText")
        .WithTags(Tag);

    // What is wrong where, by item index and parameter; never a value of the request.
    private static List<object> Errors(ReadTextRequest? request)
    {
        if (request?.Items is not { Count: > 0 } items) return [new { parameter = "items", problem = "MISSING" }];
        var errors = new List<object>();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not { } item)
            {
                errors.Add(new { item = i, parameter = "item", problem = "MISSING" });
                continue;
            }
            if (item.Texts is not { Count: > 0 } texts || texts.Any(t => t is null)) errors.Add(new { item = i, parameter = "texts", problem = "MISSING" });
            else if (texts.Any(t => t!.Length > HostSetup.MaxFileBytes)) errors.Add(new { item = i, parameter = "texts", problem = "SIZE" });
            if (item.Names is not { } names || names.Any(string.IsNullOrWhiteSpace)) errors.Add(new { item = i, parameter = "names", problem = "MISSING" });
        }
        return errors;
    }
}
