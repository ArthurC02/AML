using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformNewsStageReadings(HttpClient http, TimeSpan timeout, TimeProvider clock, Func<string, string, bool> knownCode,
    Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    public const string HttpClientName = "aml-platform";

    private const string Path = "v1/readings";

    private static readonly IReadOnlyDictionary<string, NewsReading> None = new Dictionary<string, NewsReading>();

    public bool ReadsDigests => true;

    public static HttpMessageHandler Handler() => new SocketsHttpHandler
    {
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.ReadingKey, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.Count == 0) return None;

        var body = JsonSerializer.Serialize(new ReadTextRequest([.. requests.Select(r => new ReadTextItem([.. r.Texts], [.. r.Names],
            r.PublishedOn is { } dates && dates.Any(d => d is not null) ? [.. dates] : null, r.DigestOnly ? true : null))], asOf), PlatformJson.Outbound);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, body);
        var (_, answer) = await PlatformCall.SendAsync(http, message, timeout, clock,
            observe is null ? null : (status, elapsed) => observe(requests.Count, status, elapsed), ct).ConfigureAwait(false);
        using var document = answer!;
        return Map(requests, document, knownCode);
    }

    private static Dictionary<string, NewsReading> Map(IReadOnlyList<NewsStageRequest> requests, JsonDocument document, Func<string, string, bool> knownCode)
    {
        var root = document.RootElement;
        PlatformAnswer.RequireSchemaVersion(root, ReadTextResponse.CurrentSchemaVersion);
        if (Incomplete(root) is { } gap)
            throw new InvalidDataException($"Reading {gap.Index.ToString(CultureInfo.InvariantCulture)} of the platform's answer lacks a valid {gap.Field}.");
        if (PlatformAnswer.Absent(root, typeof(ReadTextResponse)) is { } absent)
            throw new InvalidDataException($"The platform's answer lacks a valid {absent}.");
        var read = PlatformAnswer.Read<ReadTextResponse>(document, "readText");
        if (read?.Readings is not { } readings || read.Digests is not { } digests || readings.Count != requests.Count || digests.Count != requests.Count)
            throw new InvalidDataException($"The platform answered {read?.Readings?.Count ?? 0} readings and {read?.Digests?.Count ?? 0} digest lists for {requests.Count} items.");
        var byKey = new Dictionary<string, NewsReading>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Count; i++)
            byKey.Add(requests[i].ReadingKey, Reading(requests[i], readings[i], digests[i], i, knownCode));
        return byKey;
    }

    private static NewsReading Reading(NewsStageRequest request, NewsStageReading? reading, IReadOnlyList<NewsDigestReading>? digests, int i, Func<string, string, bool> knownCode)
    {
        var at = $"$.readings[{N(i)}]";
        if ((reading is null) != request.DigestOnly)
            throw new InvalidDataException($"The platform's answer holds no valid value at {at}.");
        if (digests is not { } own || own.Count != request.Texts.Count)
            throw new InvalidDataException($"The platform answered {digests?.Count ?? 0} digests for the {request.Texts.Count} texts of item {N(i)}.");
        if ((PlatformAnswer.Invalid(reading, at) ?? PlatformAnswer.Invalid(own, $"$.digests[{N(i)}]")
            ?? (reading is { } r ? ReadingFaithfulness.StageUnfaithful(new(r.Basis, $"{at}.basis"), new(r.ReasonCodes, $"{at}.reasonCodes"),
                new(r.StageReaders, $"{at}.stageReaders"), request.Texts, knownCode) : null)
            ?? Unfaithful(own, request.Texts, i)) is { } invalid)
            throw new InvalidDataException($"The platform's answer holds no valid value at {invalid}.");
        return new NewsReading(reading, own);
    }

    private static string? Unfaithful(IReadOnlyList<NewsDigestReading> digests, IReadOnlyList<string> texts, int item) =>
        Enumerable.Range(0, digests.Count).Select(t => Unfaithful(digests[t], TextFolding.ForReading(texts[t]), $"$.digests[{N(item)}][{N(t)}]")).FirstOrDefault(path => path is not null);

    private static string? Unfaithful(NewsDigestReading digest, string text, string at) =>
        digest.People.Select((person, i) => PersonUnfaithful(person, text, $"{at}.people[{N(i)}]")).FirstOrDefault(path => path is not null)
        ?? ReadingFaithfulness.EventsUnfaithful(digest.Events, text, $"{at}.events") ?? ReadingFaithfulness.ModelUnfaithful(digest.Model, text, $"{at}.model");

    private static string? PersonUnfaithful(NewsPerson person, string text, string at) =>
        !ReadingFaithfulness.Written(person.Name, text) ? $"{at}.name" : person.Mentions < 1 ? $"{at}.mentions" : null;

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static (int Index, string Field)? Incomplete(JsonElement root)
    {
        if (!root.TryGetProperty("readings", out var rows) || rows.ValueKind != JsonValueKind.Array) return null;
        return rows.EnumerateArray().Select((row, index) => (Index: index, Field: row.ValueKind == JsonValueKind.Null ? null : Missing(row)))
            .Where(gap => gap.Field is not null).Select(gap => ((int, string)?)(gap.Index, gap.Field!)).FirstOrDefault();
    }

    private static string? Missing(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object) return "reading";
        if (!row.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !ReadingFaithfulness.StageNames.Contains(stage.GetString()!)) return "stage";
        if (!row.TryGetProperty("reasonCodes", out var codes) || codes.ValueKind != JsonValueKind.Array) return "reasonCodes";
        if (!row.TryGetProperty("relevance", out var relevance) || relevance.ValueKind != JsonValueKind.Object) return "relevance";
        if (RelevanceFacts.FirstOrDefault(fact => !relevance.TryGetProperty(fact, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) is { } missing)
            return "relevance." + missing;
        return row.TryGetProperty("stageReaders", out var readers) && readers.ValueKind != JsonValueKind.Null ? MissingFromReaders(readers) : null;
    }

    private static readonly string[] RelevanceFacts = ["datelineStatesJurisdiction", "mentionsPredicateOffence", "namedInNonPredicateConduct"];

    private static string? MissingFromReaders(JsonElement readers)
    {
        if (readers.ValueKind != JsonValueKind.Array) return "stageReaders";
        return readers.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("reader", out var name) || name.ValueKind != JsonValueKind.String)
            ? "stageReaders[].reader" : null;
    }
}
