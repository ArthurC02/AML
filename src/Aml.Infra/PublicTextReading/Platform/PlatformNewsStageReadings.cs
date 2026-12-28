using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.Platform;
using static Aml.Infra.Platform.PlatformAnswer;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformNewsStageReadings(PlatformCall platform, Func<string, string, bool> knownCode, Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    public const string HttpClientName = "aml-platform";

    private const string Path = "v1/readings";

    private static readonly IReadOnlyDictionary<string, NewsReading> None = new Dictionary<string, NewsReading>();

    public bool ReadsDigests => true;

    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        if (requests.Count == 0) return None;

        var body = JsonSerializer.Serialize(new ReadTextRequest([.. requests.Select(r => new ReadTextItem([.. r.Texts], [.. r.Names],
            r.PublishedOn is { } dates && dates.Any(d => d is not null) ? [.. dates] : null, r.DigestOnly ? true : null))], asOf), PlatformJson.Outbound);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, body);
        var answer = (await platform.AskAsync<ReadTextResponse>(message, Operation, observe is null ? null : (status, elapsed) => observe(requests.Count, status, elapsed), ct).ConfigureAwait(false))!;
        if (answer.Readings.Count != requests.Count || answer.Digests.Count != requests.Count)
            throw new PlatformUnavailableException($"The platform answered {answer.Readings.Count} readings and {answer.Digests.Count} digest lists for {requests.Count} items.");
        return requests.Select((request, i) => (request.ReadingKey, Reading: Reading(request, answer, i))).ToDictionary(r => r.ReadingKey, r => r.Reading, StringComparer.Ordinal);
    }

    private static readonly PlatformOperation Operation = new("readText", ReadTextResponse.CurrentSchemaVersion, NullableItems: "$.readings");

    private NewsReading Reading(NewsStageRequest request, ReadTextResponse answer, int i)
    {
        var (reading, digests, at) = (answer.Readings[i], answer.Digests[i], $"$.readings[{N(i)}]");
        if ((reading is null) != request.DigestOnly) throw Refused(Operation.Name, at);
        if (digests.Count != request.Texts.Count)
            throw new PlatformUnavailableException($"The platform answered {digests.Count} digests for the {request.Texts.Count} texts of item {N(i)}.");
        if (((reading is { } r ? new StageFaithfulness(request.Texts, knownCode).Unfaithful(new(r.Basis, $"{at}.basis"), new(r.ReasonCodes, $"{at}.reasonCodes"),
                new(r.StageReaders, $"{at}.stageReaders")) : null)
            ?? Unfaithful(digests, request.Texts, i)) is { } invalid)
            throw Refused(Operation.Name, invalid);
        return new NewsReading(reading, digests);
    }

    private static string? Unfaithful(IReadOnlyList<NewsDigestReading> digests, IReadOnlyList<string> texts, int item) =>
        Enumerable.Range(0, digests.Count).Select(t => Unfaithful(digests[t], TextFolding.ForReading(texts[t]), $"$.digests[{N(item)}][{N(t)}]")).FirstOrDefault(path => path is not null);

    private static string? Unfaithful(NewsDigestReading digest, string text, string at) =>
        digest.People.Select((person, i) => PersonUnfaithful(person, text, $"{at}.people[{N(i)}]")).FirstOrDefault(path => path is not null)
        ?? ReadingFaithfulness.EventsUnfaithful(digest.Events, text, $"{at}.events") ?? ReadingFaithfulness.ModelUnfaithful(digest.Model, text, $"{at}.model")
        ?? ReadingFaithfulness.FactsUnfaithful(digest.ArticleFacts, text, $"{at}.articleFacts");

    private static string? PersonUnfaithful(NewsPerson person, string text, string at)
    {
        if (!ReadingFaithfulness.Written(person.Name, text)) return $"{at}.name";
        return person.Mentions < 1 ? $"{at}.mentions" : null;
    }
}
