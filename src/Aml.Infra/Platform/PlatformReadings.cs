using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Screening;
using Aml.Core.Shared;

namespace Aml.Infra.Platform;

/// <summary>One item of <c>readText</c> (platform-contract.md): one Profile's attached news texts in file order, its
/// names, each text's publication date (null where it has none; the list left out when none has one) and whether its stage
/// is read. Nothing else: no key, no Profile id; the answer is matched by position.</summary>
/// <param name="DigestOnly">True: only the digests of the texts are read, not their stage; left out otherwise.</param>
public sealed record ReadTextItem(IReadOnlyList<string?>? Texts, IReadOnlyList<string?>? Names, IReadOnlyList<PartialDate?>? PublishedOn = null, bool? DigestOnly = null);

/// <summary>The body of <c>POST /v1/readings</c>: the items of one analysis, read in one call, and the analysis date the
/// digests read (it bounds a written year of an undated text).</summary>
public sealed record ReadTextRequest(IReadOnlyList<ReadTextItem?>? Items, DateOnly? AsOf = null);

/// <summary>The answer of <c>POST /v1/readings</c>, in the items' order: one stage reading per item (null for an item read for
/// its digests only), and per item the digest reading of each of its texts, in the texts' order.</summary>
public sealed record ReadTextResponse(int SchemaVersion, IReadOnlyList<NewsStageReading?> Readings, IReadOnlyList<IReadOnlyList<NewsDigestReading>> Digests)
{
    /// <summary>The shape this build writes and reads; another is refused, not half-read.</summary>
    public const int CurrentSchemaVersion = 2;
}

/// <summary>
/// The bank side's client of the platform's <c>readText</c> (platform-contract.md): all requests of one analysis as one
/// <c>POST /v1/readings</c>, the readings and digests mapped back to the requests' keys by position. The body holds the
/// requests' texts, names and publication dates and the analysis date only; the one header beyond content type and accept is
/// <c>traceparent</c>, set from the current activity (<see cref="PlatformCall"/>), and the composition gives the handler no
/// propagator, so no baggage leaves (<see cref="Handler"/>). It reads the digests (<see cref="ReadsDigests"/>): the bank host
/// in the platform mode builds none and composes no news model.
/// </summary>
/// <param name="http">Its base address is the platform's root (Platform:Url); its own timeout is not used.</param>
/// <param name="timeout">One overall timeout for the call (Platform:TimeoutSeconds), measured on <paramref name="clock"/>.</param>
/// <param name="observe">Told the count of items, the HTTP status (null with none) and the elapsed time of every call.</param>
public sealed class PlatformNewsStageReadings(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<int, int?, TimeSpan>? observe = null) : INewsStageReadings
{
    /// <summary>The name of the HttpClient both clients of the platform (this one and <see cref="PlatformDocuments"/>) use in the composition.</summary>
    public const string HttpClientName = "aml-platform";

    private const string Path = "v1/readings";

    private static readonly IReadOnlyDictionary<string, NewsReading> None = new Dictionary<string, NewsReading>();

    public bool ReadsDigests => true;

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
    /// <exception cref="InvalidDataException">JSON that is not the contract's: another or missing schemaVersion, another count
    /// of readings or digests, a field missing, a quote not in the text sent.</exception>
    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.Key, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.Count == 0) return None;

        var body = JsonSerializer.Serialize(new ReadTextRequest([.. requests.Select(r => new ReadTextItem([.. r.Texts], [.. r.Names],
            r.PublishedOn is { } dates && dates.Any(d => d is not null) ? [.. dates] : null, r.DigestOnly ? true : null))], asOf), PlatformCall.Outbound);
        using var message = PlatformCall.Request(HttpMethod.Post, Path, body);
        var (_, answer) = await PlatformCall.SendAsync(http, message, timeout, clock,
            observe is null ? null : (status, elapsed) => observe(requests.Count, status, elapsed), ct).ConfigureAwait(false);
        using var document = answer!;
        return Map(requests, document);
    }

    // JSON of another shape, version or count came from the platform: a defect, refused.
    private static Dictionary<string, NewsReading> Map(IReadOnlyList<NewsStageRequest> requests, JsonDocument document)
    {
        var root = document.RootElement;
        PlatformCall.RequireSchemaVersion(root, ReadTextResponse.CurrentSchemaVersion);
        // Every mandatory field of every reading and digest is on the wire, before any is used: an omitted one would deserialise
        // to a default (stage UNKNOWN, relevance false, an event's first type) that the Case would take as the platform's reading.
        if (root.TryGetProperty("readings", out var rows) && rows.ValueKind == JsonValueKind.Array)
            foreach (var (row, index) in rows.EnumerateArray().Select((r, i) => (r, i)))
                if (row.ValueKind != JsonValueKind.Null && Missing(row) is { } field)
                    throw new InvalidDataException($"Reading {index.ToString(CultureInfo.InvariantCulture)} of the platform's answer lacks a valid {field}.");
        if (PlatformCall.Absent(root, typeof(ReadTextResponse)) is { } absent)
            throw new InvalidDataException($"The platform's answer lacks a valid {absent}.");
        // Read strictly (PlatformCall.Wire), so the fields checked above are the fields used here.
        var read = PlatformCall.Read<ReadTextResponse>(document, "readText");
        if (read?.Readings is not { } readings || read.Digests is not { } digests || readings.Count != requests.Count || digests.Count != requests.Count)
            throw new InvalidDataException($"The platform answered {read?.Readings?.Count ?? 0} readings and {read?.Digests?.Count ?? 0} digest lists for {requests.Count} items.");
        var byKey = new Dictionary<string, NewsReading>(StringComparer.Ordinal);
        for (var i = 0; i < requests.Count; i++)
        {
            var at = $"$.readings[{i.ToString(CultureInfo.InvariantCulture)}]";
            // A stage reading for every item read for its stage, none for an item read for its digests only.
            if ((readings[i] is null) != requests[i].DigestOnly)
                throw new InvalidDataException($"The platform's answer holds no valid value at {at}.");
            if (digests[i] is not { } own || own.Count != requests[i].Texts.Count)
                throw new InvalidDataException($"The platform answered {digests[i]?.Count ?? 0} digests for the {requests[i].Texts.Count} texts of item {i.ToString(CultureInfo.InvariantCulture)}.");
            if ((PlatformCall.Invalid(readings[i], at) ?? PlatformCall.Invalid(own, $"$.digests[{i.ToString(CultureInfo.InvariantCulture)}]")
                ?? Unfaithful(own, requests[i].Texts, i)) is { } invalid)
                throw new InvalidDataException($"The platform's answer holds no valid value at {invalid}.");
            byKey.Add(requests[i].Key, new NewsReading(readings[i], own));
        }
        return byKey;
    }

    // The path of the first value of a digest that cannot be what the digest reads from the text this host sent at that item
    // and place (read in its reading fold, as the digest reads it): a quote that is not a span of it (a rule's quote cut at its
    // limit ends with an ellipsis); a person's name, an event's actor, a model entity's name or other form that is not written
    // in it (a Profile name is matched ignoring case, as the digest matches it; an entity named by its merged masked form
    // stands for one of its forms); a mention count below one (every person and entity is read from at least one mention);
    // a probability outside [0, 1]. Null when there is none. What a value cannot be checked against: platform-contract.md#operations.
    private static string? Unfaithful(IReadOnlyList<NewsDigestReading> digests, IReadOnlyList<string> texts, int item)
    {
        static string N(int i) => i.ToString(CultureInfo.InvariantCulture);
        for (var t = 0; t < digests.Count; t++)
        {
            var text = TextFolding.ForReading(texts[t]);
            var at = $"$.digests[{N(item)}][{N(t)}]";
            foreach (var (person, i) in digests[t].People.Select((x, i) => (x, i)))
            {
                if (!Written(person.Name, text)) return $"{at}.people[{N(i)}].name";
                if (person.Mentions < 1) return $"{at}.people[{N(i)}].mentions";
            }
            foreach (var (e, i) in digests[t].Events.Select((x, i) => (x, i)))
            {
                if (!InText(e.Quote, text)) return $"{at}.events[{N(i)}].quote";
                if (e.Actor is { } actor && !Written(actor, text)) return $"{at}.events[{N(i)}].actor";
            }
            foreach (var (entity, e) in (digests[t].Model?.Entities ?? []).Select((x, i) => (x, i)))
            {
                var path = $"{at}.model.entities[{N(e)}]";
                if (!Written(entity.Name, text) && !entity.OtherForms.Any(f => Written(f, text) && CjkText.MaskedForm(f) == entity.Name)) return $"{path}.name";
                if (entity.OtherForms.Select((f, k) => (f, k)).FirstOrDefault(x => !Written(x.f, text)) is { f: not null } form) return $"{path}.otherForms[{N(form.k)}]";
                if (entity.Mentions < 1) return $"{path}.mentions";
                foreach (var (v, k) in entity.Events.Select((x, k) => (x, k)))
                {
                    if (!InText(v.Quote, text)) return $"{path}.events[{N(k)}].quote";
                    if (v.Probability is < 0 or > 1 || double.IsNaN(v.Probability)) return $"{path}.events[{N(k)}].probability";
                }
            }
        }
        return null;
    }

    private static bool InText(string quote, string text) =>
        quote.Length > 0 && (text.Contains(quote, StringComparison.Ordinal) || (quote.Length > 1 && quote[^1] == '…' && text.Contains(quote[..^1], StringComparison.Ordinal)));

    private static bool Written(string name, string text) => name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);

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
