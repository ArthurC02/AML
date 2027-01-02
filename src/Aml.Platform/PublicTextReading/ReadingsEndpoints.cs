using System.Globalization;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Platform.Host;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Aml.Platform.PublicTextReading;

internal static partial class ReadingsEndpoints
{
    public const string Tag = "Readings";

    private const string Fix = "Send {\"items\": [{\"texts\": [{\"text\": \"…\"}, {\"documentId\": \"…\", \"textHash\": \"…\"}], \"names\": [\"…\"], "
        + "\"publishedOn\": [{\"year\": 2026, \"month\": 12, \"day\": 1}, null], \"digestOnly\": false}], \"asOf\": \"2026-12-01\"}: "
        + "1 to 100 items, each with at least one text, each text either itself (text), of at most 5,242,880 characters, or a page this platform holds (documentId and textHash), its names (possibly none), "
        + "none of them blank, and, if given, one publication date per text (null where it has none), each a real publication date (1990 or later), and an asOf of 1990 or later; "
        + "publishedOn, digestOnly and asOf may be left out, and there is no other field.";

    public static void AddReadings(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        services.AddStageModels(configuration, batchOptions);
        configuration.RequireServedJudgmentVersion();
        services.AddNewsModel(configuration);
        services.AddSingleton<AttachedNewsReadings>();
    }

    public static void MapReadings(this IEndpointRouteBuilder app) =>
        app.MapPost("/v1/readings", ReadTextAsync)
        .Accepts<ReadTextRequest>("application/json")
        .WithSummary("Read the stage and the digests of the news attached to list Profiles and received-page persons, streamed an item a line as it is read")
        .WithDescription(Description)
        .ProducesBodyProblems()
        .WithName(PlatformNewsStageReadings.ReadText)
        .WithTags(Tag);

    private static readonly string Description = "Use it to read texts already in hand, as of a list Profile's news, for the persons named; readUrls takes a page by its URL. Each item is one Profile's news texts, in file order, the Profile's names, optionally each text's publication date (publishedOn, null where "
            + "it has none) and digestOnly (true: the item's stage is not read); the request may give the analysis date (asOf), which bounds a written year of an undated text. "
            + "A text is given itself (text) or as a page this platform holds (documentId and textHash, the upper-case hex SHA-256 of the page's text as UTF-8, its full-width letters and digits made half-width and its compatibility ideographs unified), then read as held here. "
            + "Nothing else is sent: no key of a Profile, no Case, nothing of a customer. "
            + $"The answer is 200 {GetDocumentsRequest.MediaType}, one JSON object a line, each written as soon as it is known; the schema is that of one line. A line per item, in any order, with item, the item's "
            + "place in the request counted from 0: reading, absent for a digestOnly item: the "
            + "stage, its basis, the condition reason codes (STAGE_READERS_DISAGREE, STAGE_READER_NO_ANSWER, STAGE_NEWS_ITEMS_DIFFER, STAGE_SECOND_LOOK_CONFIRMED), each stage "
            + "reader's result when models are configured, and the Article 22 relevance facts; and digests, the digest reading of each text in the texts' order: the "
            + "people, the legal events, when a news model is configured its readout with its version, and when a language model is configured the sentences of the "
            + "article it pointed at for the method, place and date of the deed (articleFacts, each a literal sentence of the text; absent when the article was not read). The caller cites and summarises each digest itself. "
            + "Or problem alone: PAGE_NOT_HELD, a page of the item is not held here, is not read or has another text: send the item with its text; ITEM_NOT_READ, reading the item failed: ask it again. Neither touches another item. "
            + $"Whenever no line was written for {GetDocumentsRequest.HeartbeatInterval.TotalSeconds:0} seconds, a heartbeat line {{waiting}}, the items not yet answered; then the last line {{end: true, complete, pending}}. "
            + "A stream without its last line was cut off: the lines that came stand, and the rest is asked again. "
            + "The items of one request are read as one analysis: the language model's single time budget is spent across them and its questions are asked "
            + $"in item order. Nothing of the request is kept, logged or traced but its request id. No items or more than {ReadTextRequest.MaxItems}, an item without a text, without "
            + "its names, with a blank name, with a text over 5,242,880 characters or given neither way or both, with a publishedOn list of another length than its texts or with a publication date that is not a "
            + "real one (before 1990, a placeholder) is INVALID_REQUEST, errors[] naming the item by index, and so is an asOf before 1990; a body that is not readable JSON (MALFORMED) or has another field than these, matched by case (UNKNOWN_FIELD), is INVALID_REQUEST with a fixed detail that quotes nothing of it, and a body that is not application/json is HTTP_ERROR (415).";

    private static async Task<Results<AnswerStream<ReadTextLine>, ProblemHttpResult>> ReadTextAsync(HttpRequest http, AttachedNewsReadings readings, DocumentReceiver documents, CancellationToken ct)
    {
        var (request, refused) = await RequestBody.ReadAsync<ReadTextRequest>(http, Fix, ct);
        RequestUse.Of(http.HttpContext).Units = request?.Items?.Count;
        if (refused is not null) return refused;
        if (Errors(request) is { Count: > 0 } errors)
            return ProblemResponses.Invalid("Some items cannot be read.", Fix, [.. errors]);
        var pages = await PagesAsync(request!.Items!.SelectMany(item => item!.Texts!), documents, ct);
        var texts = pages.ToDictionary(page => page.Key, page => page.Value.Text);
        var items = request.Items!.Select((item, i) => Request(item!, i.ToString(CultureInfo.InvariantCulture), texts)).ToLookup(r => r.Texts.All(text => text is not null));
        var logger = http.HttpContext.RequestServices.GetRequiredService<ILogger<AttachedNewsReadings>>();
        var lines = items[false].Select(r => new ReadTextLine(r.ReadingKey, Problem: ReadTextProblem.PageNotHeld)).ToAsyncEnumerable()
            .Concat(readings.ReadAsync([.. items[true]], request.AsOf, pages.Values.Select(page => page.Scores).OfType<EventScores>(), ct).Select(async ((string Key, Task<NewsReading> Reading) read, CancellationToken _) => await LineAsync(read.Key, read.Reading, logger)));
        return new AnswerStream<ReadTextLine>([.. Enumerable.Range(0, request.Items!.Count).Select(i => i.ToString(CultureInfo.InvariantCulture))], lines, line => line.Item);
    }

    private static async Task<Dictionary<(string, string), (string Text, EventScores? Scores)>> PagesAsync(IEnumerable<AskedText?> texts, DocumentReceiver documents, CancellationToken ct)
    {
        List<DocumentId> named = [.. texts.Select(text => DocumentId.TryParse(text!.DocumentId, out var id) ? id : (DocumentId?)null).OfType<DocumentId>()];
        return await documents.GetAllAsync(named, TimeSpan.Zero, ct).Where(page => page.Record is { Status: DocumentStatus.Read, Text: not null })
            .Select(page => (Id: page.DocumentId.ToString(), Text: TextFolding.ForReading(page.Record!.Text!), page.EventScores))
            .ToDictionaryAsync(page => (page.Id, DocumentRecord.TextHash(page.Text)), page => (page.Text, page.EventScores), cancellationToken: ct);
    }

    private static NewsStageRequest Request(ReadTextItem item, string key, Dictionary<(string, string), string> pages) =>
        new(key, [.. item.Texts!.Select(asked => asked!.Text ?? pages.GetValueOrDefault((asked.DocumentId!, asked.TextHash!))!)], [.. item.Names!.Select(n => n!)], item.PublishedOn, item.DigestOnly == true);

    private static async Task<ReadTextLine> LineAsync(string item, Task<NewsReading> reading, ILogger logger)
    {
        try
        {
            var read = await reading;
            return new(item, read.Stage, read.Digests);
        }
#pragma warning disable CA1031
        catch (Exception e) when (e is not OutOfMemoryException)
#pragma warning restore CA1031
        {
            NotRead(logger, e.GetType());
            return new(item, Problem: ReadTextProblem.ItemNotRead);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "readText: an item could not be read ({Failure})")]
    private static partial void NotRead(ILogger logger, Type failure);

    private static List<object> Errors(ReadTextRequest? request)
    {
        if (RequestBody.CountProblem(request?.Items?.Count, ReadTextRequest.MaxItems) is { } problem) return [new { parameter = "items", problem }];
        var errors = request!.Items!.SelectMany(ItemErrors).ToList();
        if (request.AsOf is { Year: < PartialDate.EarliestPublication }) errors.Add(new { parameter = "asOf", problem = "RANGE" });
        return errors;
    }

    private static List<object> ItemErrors(ReadTextItem? item, int i)
    {
        if (item is null) return [new { item = i, parameter = "item", problem = "MISSING" }];
        var errors = new List<object>();
        if (item.Texts is not { Count: > 0 } texts || !texts.All(IsGivenOneWay)) errors.Add(new { item = i, parameter = "texts", problem = "MISSING" });
        else if (texts.Any(t => t!.Text?.Length > HostSetup.MaxFileBytes)) errors.Add(new { item = i, parameter = "texts", problem = "SIZE" });
        if (item.Names is not { } names || names.Any(string.IsNullOrWhiteSpace)) errors.Add(new { item = i, parameter = "names", problem = "MISSING" });
        if (item.PublishedOn is { } dates && dates.Count != (item.Texts?.Count ?? 0)) errors.Add(new { item = i, parameter = "publishedOn", problem = "COUNT" });
        else if (item.PublishedOn?.Any(d => d is { } x && !x.IsRealPublicationDate()) == true) errors.Add(new { item = i, parameter = "publishedOn", problem = "RANGE" });
        return errors;
    }

    private static bool IsGivenOneWay(AskedText? asked) => asked is { Text: not null, DocumentId: null, TextHash: null } or { Text: null, DocumentId: not null, TextHash: not null };
}
