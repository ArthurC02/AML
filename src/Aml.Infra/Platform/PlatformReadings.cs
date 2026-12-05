using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Screening;

namespace Aml.Infra.Platform;

/// <summary>One item of <c>readText</c> (platform-contract.md): one Profile's attached news texts in file order and its
/// names. Nothing else: no key, no Profile id; the answer is matched by position.</summary>
public sealed record ReadTextItem(IReadOnlyList<string?>? Texts, IReadOnlyList<string?>? Names);

/// <summary>The body of <c>POST /v1/readings</c>: the items of one analysis, read in one call.</summary>
public sealed record ReadTextRequest(IReadOnlyList<ReadTextItem?>? Items);

/// <summary>The answer of <c>POST /v1/readings</c>: one stage reading per item, in the items' order.</summary>
public sealed record ReadTextResponse(int SchemaVersion, IReadOnlyList<NewsStageReading> Readings)
{
    /// <summary>The shape this build writes and reads; a newer one is refused, not half-read.</summary>
    public const int CurrentSchemaVersion = 1;
}

/// <summary>
/// The bank side's client of the platform's <c>readText</c> (platform-contract.md): all requests of one analysis as one
/// <c>POST /v1/readings</c>, the readings mapped back to the requests' keys by position. The body holds the requests'
/// texts and names only; the one header beyond content type and accept is <c>traceparent</c>, set from the current
/// activity (<see cref="PlatformCall"/>), and the composition gives the handler no propagator, so no baggage leaves (<see cref="Handler"/>).
/// </summary>
/// <param name="http">Its base address is the platform's root (Platform:Url); its own timeout is not used.</param>
/// <param name="timeout">One overall timeout for the call (Platform:TimeoutSeconds), measured on <paramref name="clock"/>.</param>
/// <param name="observe">Told the count of items, the HTTP status (null with none) and the elapsed time of every call.</param>
public sealed class PlatformNewsStageReadings(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    /// <summary>The name of the HttpClient both clients of the platform (this one and <see cref="PlatformDocuments"/>) use in the composition.</summary>
    public const string HttpClientName = "aml-platform";

    private const string Path = "v1/readings";

    private static readonly IReadOnlyDictionary<string, NewsStageReading> None = new Dictionary<string, NewsStageReading>();

    /// <summary>The primary handler: no header propagator, so the handler adds no trace or baggage header of its own; no
    /// redirect followed, so a request is never sent on to another location (a 3xx is a refusal); no cookie kept or sent; its connections are
    /// renewed every two minutes, so a long-lived client follows a change of the platform's address.</summary>
    public static HttpMessageHandler Handler() => new SocketsHttpHandler
    {
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        AllowAutoRedirect = false,
        UseCookies = false, // a cookie set by anything in front of the platform would tie later Cases' requests together
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    /// <exception cref="PlatformUnavailableException">Unreachable, past <c>timeout</c>, a 5xx, 408 or 429, or a 200 that is
    /// not JSON (something between the hosts answered, not the platform).</exception>
    /// <exception cref="PlatformRequestRejectedException">Any other status that is not success (400: a defect of this client; a 3xx).</exception>
    /// <exception cref="InvalidDataException">JSON that is not the contract's: a newer or missing schemaVersion, another count of readings.</exception>
    public async Task<IReadOnlyDictionary<string, NewsStageReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.Key, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.Count == 0) return None;

        var body = JsonSerializer.Serialize(new ReadTextRequest([.. requests.Select(r => new ReadTextItem([.. r.Texts], [.. r.Names]))]), CaseJson.Options);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, body);
        var (_, answer) = await PlatformCall.SendAsync(http, message, timeout, clock,
            observe is null ? null : (status, elapsed) => observe(requests.Count, status, elapsed), ct).ConfigureAwait(false);
        using var document = answer!;
        return Map(requests, document);
    }

    // JSON of another shape, version or count came from the platform: a defect, refused.
    private static Dictionary<string, NewsStageReading> Map(IReadOnlyList<NewsStageRequest> requests, JsonDocument document)
    {
        PlatformCall.RequireSchemaVersion(document.RootElement, ReadTextResponse.CurrentSchemaVersion);
        // Every mandatory field of every reading is on the wire, before any is used: an omitted one would deserialise to a
        // default (stage UNKNOWN, relevance false) that the source condition would take as the platform's reading.
        if (document.RootElement.TryGetProperty("readings", out var rows) && rows.ValueKind == JsonValueKind.Array)
            foreach (var (row, index) in rows.EnumerateArray().Select((r, i) => (r, i)))
                if (Missing(row) is { } field)
                    throw new InvalidDataException($"Reading {index.ToString(CultureInfo.InvariantCulture)} of the platform's answer lacks a valid {field}.");
        // Read strictly (PlatformCall.Wire), so the fields checked above are the fields used here.
        var read = PlatformCall.Read<ReadTextResponse>(document, "readText");
        if (read?.Readings is not { } readings || readings.Count != requests.Count || readings.Any(r => r is null))
            throw new InvalidDataException($"The platform answered {read?.Readings?.Count ?? 0} readings for {requests.Count} items.");
        if (PlatformCall.Invalid(readings, "$.readings") is { } at)
            throw new InvalidDataException($"The platform's answer holds no valid value at {at}.");
        var byKey = new Dictionary<string, NewsStageReading>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Count; i++) byKey.Add(requests[i].Key, readings[i]);
        return byKey;
    }

    // The first mandatory field a reading lacks, or holds in another form; null when it has them all.
    private static string? Missing(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object) return "reading";
        if (!row.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !PlatformCall.StageNames.Contains(stage.GetString()!)) return "stage";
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
