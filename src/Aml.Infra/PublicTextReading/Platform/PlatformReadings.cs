using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>The bank's client of the platform's <c>readText</c> (platform-contract.md#operations): all requests of one
/// analysis in one call. No trace context or baggage leaves (<see cref="Handler"/>).</summary>
public sealed class PlatformNewsStageReadings(HttpClient http, TimeSpan timeout, TimeProvider clock, Func<string, string, bool> knownCode,
    Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    /// <summary>Shared by every client of the platform.</summary>
    public const string HttpClientName = "aml-platform";

    private const string Path = "v1/readings";

    private static readonly IReadOnlyDictionary<string, NewsReading> None = new Dictionary<string, NewsReading>();

    public bool ReadsDigests => true;

    /// <summary>No redirect followed: a request is never sent on to another location. Connections renewed so a long-lived
    /// client follows a change of the platform's address.</summary>
    public static HttpMessageHandler Handler() => new SocketsHttpHandler
    {
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false, // a cookie set by anything in front of the platform would tie later Cases' requests together
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.ReadingKey, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.Count == 0) return None;

        var body = JsonSerializer.Serialize(new ReadTextRequest([.. requests.Select(r => new ReadTextItem([.. r.Texts], [.. r.Names],
            r.PublishedOn is { } dates && dates.Any(d => d is not null) ? [.. dates] : null, r.DigestOnly ? true : null))], asOf), PlatformCall.Outbound);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, body);
        var (_, answer) = await PlatformCall.SendAsync(http, message, timeout, clock,
            observe is null ? null : (status, elapsed) => observe(requests.Count, status, elapsed), ct).ConfigureAwait(false);
        using var document = answer!;
        return Map(requests, document, knownCode);
    }

    private static Dictionary<string, NewsReading> Map(IReadOnlyList<NewsStageRequest> requests, JsonDocument document, Func<string, string, bool> knownCode)
    {
        var root = document.RootElement;
        PlatformCall.RequireSchemaVersion(root, ReadTextResponse.CurrentSchemaVersion);
        // An omitted field would deserialise to a default (stage UNKNOWN, relevance false) the Case would take as read.
        if (Incomplete(root) is { } gap)
            throw new InvalidDataException($"Reading {gap.Index.ToString(CultureInfo.InvariantCulture)} of the platform's answer lacks a valid {gap.Field}.");
        if (PlatformCall.Absent(root, typeof(ReadTextResponse)) is { } absent)
            throw new InvalidDataException($"The platform's answer lacks a valid {absent}.");
        var read = PlatformCall.Read<ReadTextResponse>(document, "readText");
        if (read?.Readings is not { } readings || read.Digests is not { } digests || readings.Count != requests.Count || digests.Count != requests.Count)
            throw new InvalidDataException($"The platform answered {read?.Readings?.Count ?? 0} readings and {read?.Digests?.Count ?? 0} digest lists for {requests.Count} items.");
        var byKey = new Dictionary<string, NewsReading>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Count; i++)
        {
            var at = $"$.readings[{i.ToString(CultureInfo.InvariantCulture)}]";
            if ((readings[i] is null) != requests[i].DigestOnly)
                throw new InvalidDataException($"The platform's answer holds no valid value at {at}.");
            if (digests[i] is not { } own || own.Count != requests[i].Texts.Count)
                throw new InvalidDataException($"The platform answered {digests[i]?.Count ?? 0} digests for the {requests[i].Texts.Count} texts of item {i.ToString(CultureInfo.InvariantCulture)}.");
            if ((PlatformCall.Invalid(readings[i], at) ?? PlatformCall.Invalid(own, $"$.digests[{i.ToString(CultureInfo.InvariantCulture)}]")
                ?? (readings[i] is { } r ? ReadingFaithfulness.StageUnfaithful(r.Basis, r.ReasonCodes, r.StageReaders, requests[i].Texts, $"{at}.basis", $"{at}.reasonCodes", $"{at}.stageReaders", knownCode) : null)
                ?? Unfaithful(own, requests[i].Texts, i)) is { } invalid)
                throw new InvalidDataException($"The platform's answer holds no valid value at {invalid}.");
            byKey.Add(requests[i].ReadingKey, new NewsReading(readings[i], own));
        }
        return byKey;
    }

    // What a value cannot be checked against: platform-contract.md#operations.
    private static string? Unfaithful(IReadOnlyList<NewsDigestReading> digests, IReadOnlyList<string> texts, int item)
    {
        for (var t = 0; t < digests.Count; t++)
            if (Unfaithful(digests[t], TextFolding.ForReading(texts[t]), $"$.digests[{N(item)}][{N(t)}]") is { } path) return path;
        return null;
    }

    private static string? Unfaithful(NewsDigestReading digest, string text, string at)
    {
        foreach (var (person, i) in digest.People.Select((x, i) => (x, i)))
        {
            if (!ReadingFaithfulness.Written(person.Name, text)) return $"{at}.people[{N(i)}].name";
            if (person.Mentions < 1) return $"{at}.people[{N(i)}].mentions";
        }
        return ReadingFaithfulness.EventsUnfaithful(digest.Events, text, $"{at}.events") ?? ReadingFaithfulness.ModelUnfaithful(digest.Model, text, $"{at}.model");
    }

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    // A null reading is checked later, against its item.
    private static (int Index, string Field)? Incomplete(JsonElement root)
    {
        if (!root.TryGetProperty("readings", out var rows) || rows.ValueKind != JsonValueKind.Array) return null;
        foreach (var (row, index) in rows.EnumerateArray().Select((r, i) => (r, i)))
            if (row.ValueKind != JsonValueKind.Null && Missing(row) is { } field) return (index, field);
        return null;
    }

    private static string? Missing(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object) return "reading";
        if (!row.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !ReadingFaithfulness.StageNames.Contains(stage.GetString()!)) return "stage";
        if (!row.TryGetProperty("reasonCodes", out var codes) || codes.ValueKind != JsonValueKind.Array) return "reasonCodes";
        if (!row.TryGetProperty("relevance", out var relevance) || relevance.ValueKind != JsonValueKind.Object) return "relevance";
        foreach (var fact in new[] { "datelineStatesJurisdiction", "mentionsPredicateOffence", "namedInNonPredicateConduct" })
            if (!relevance.TryGetProperty(fact, out var value) || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "relevance." + fact;
        if (row.TryGetProperty("stageReaders", out var readers) && readers.ValueKind != JsonValueKind.Null)
        {
            if (readers.ValueKind != JsonValueKind.Array) return "stageReaders";
            if (readers.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("reader", out var name) || name.ValueKind != JsonValueKind.String))
                return "stageReaders[].reader";
        }
        return null;
    }
}
