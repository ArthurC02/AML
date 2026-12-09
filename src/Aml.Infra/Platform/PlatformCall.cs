using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.Cases;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;

namespace Aml.Infra.Platform;

/// <summary>
/// One call of the bank side's clients to the platform (platform-contract.md), whichever the operation: the request with
/// <c>Accept</c> and nothing else, no trace context (a trace id shared by a Case's calls would tie them together on the
/// platform, which starts its own trace); one overall timeout; the answer's status
/// mapped to unavailability or refusal; the answer read as JSON; and the checks every answer shares.
/// </summary>
internal static class PlatformCall
{
    /// <summary>The stage names as the Case's JSON writes them.</summary>
    public static readonly HashSet<string> StageNames = [.. Enum.GetNames<LegalStage>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    /// <summary>
    /// How an answer is read: the Case's JSON (camelCase, enums by their names) made strict, so that what the checks see is what
    /// is used. Property names match by case only, so a key repeated in another casing is not read at all, never as the
    /// value checked; a property given twice refuses the answer; an enum must be exactly one of its names (<see cref="ExactEnum{T}"/>),
    /// never a number, a numeral or a comma list of names, all of which the Case's own JSON reads. A number must be a JSON
    /// number, never a quoted numeral; a property the type does not have (also one in another casing, `Model` for `model`)
    /// refuses the answer, so it is never read silently as absent: a new field comes with a new schemaVersion.
    /// </summary>
    public static readonly JsonSerializerOptions Wire = CreateWire();

    /// <summary>
    /// How a request is written: the Case's JSON with non-ASCII text left as UTF-8, not escaped as \uXXXX, which would double
    /// the body of a CJK text. The relaxed encoder is safe here: the body is JSON sent over HTTP to the platform, never
    /// embedded in HTML or script.
    /// </summary>
    public static readonly JsonSerializerOptions Outbound = CreateOutbound();

    private static JsonSerializerOptions CreateWire()
    {
        var o = new JsonSerializerOptions(CaseJson.Options)
        {
            PropertyNameCaseInsensitive = false,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        o.Converters.Clear();
        o.Converters.Add(new ExactEnums());
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private static JsonSerializerOptions CreateOutbound()
    {
        var o = new JsonSerializerOptions(CaseJson.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private sealed class ExactEnums : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(ExactEnum<>).MakeGenericType(typeToConvert))!;
    }

    /// <summary>An enum as exactly one of its names as the Case's JSON writes them (SNAKE_CASE_UPPER); anything else is refused.</summary>
    private sealed class ExactEnum<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<string, T> ByName = Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()), StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && ByName.TryGetValue(reader.GetString()!, out var value) ? value : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()));
    }

    /// <summary>The answer as <typeparamref name="T"/> under <see cref="Wire"/>; JSON of another shape is a defect, named by its
    /// path only (a parser's message may quote the text).</summary>
    public static T? Read<T>(JsonDocument answer, string operation)
    {
        try
        {
            return answer.Deserialize<T>(Wire);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"The platform's answer is not the {operation} JSON (at {e.Path ?? "$"}).");
        }
        catch (ArgumentOutOfRangeException)
        {
            // A value its type refuses to hold (a date with month 13): its constructor's message may quote the value.
            throw new InvalidDataException($"The platform's answer is not the {operation} JSON (a value out of its range).");
        }
    }

    /// <summary>
    /// The JSON path of the first value of <paramref name="element"/>, read as <paramref name="type"/>, that the contract makes
    /// mandatory but the wire lacks: a property whose type is not nullable, absent or null (which <see cref="Read{T}"/> would
    /// fill with a default, an enum's first name or false); or a key given twice in different casings, of which the case-exact
    /// reading would take one silently. Walked through every object and list. Null when there is none.
    /// </summary>
    public static string? Absent(JsonElement element, Type type, string path = "$")
    {
        if (element.ValueKind == JsonValueKind.Array)
            return type == typeof(string) || ElementType(type) is not { } itemType ? null : AbsentInItems(element, itemType, path);
        if (element.ValueKind != JsonValueKind.Object) return null;
        var info = Wire.GetTypeInfo(Nullable.GetUnderlyingType(type) ?? type);
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        if (element.EnumerateObject().GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"{path}.{twice.Key}";
        var nullability = new System.Reflection.NullabilityInfoContext();
        // Only what is read: a property set by its constructor or a setter, not one computed from them (a date's precision).
        foreach (var property in info.Properties.Where(p => p.AssociatedParameter is not null || p.Set is not null))
            if (Absent(element, property, nullability, path) is { } at) return at;
        return null;
    }

    // The first item of a list, each read as itemType, that lacks a mandatory value.
    private static string? AbsentInItems(JsonElement list, Type itemType, string path)
    {
        var i = 0;
        foreach (var item in list.EnumerateArray())
            if (Absent(item, itemType, $"{path}[{i++.ToString(CultureInfo.InvariantCulture)}]") is { } at) return at;
        return null;
    }

    // One property of an object: absent or null where its type is not nullable, else whatever its value lacks.
    private static string? Absent(JsonElement element, System.Text.Json.Serialization.Metadata.JsonPropertyInfo property,
        System.Reflection.NullabilityInfoContext nullability, string path)
    {
        if (element.TryGetProperty(property.Name, out var value) && value.ValueKind != JsonValueKind.Null)
            return Absent(value, property.PropertyType, $"{path}.{property.Name}");
        return property.AttributeProvider is System.Reflection.PropertyInfo p && nullability.Create(p).ReadState == System.Reflection.NullabilityState.NotNull
            ? $"{path}.{property.Name}" : null;
    }

    private static Type? ElementType(Type type) =>
        type.IsArray ? type.GetElementType()
        : type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0];

    /// <summary>
    /// The JSON path of the first value of <paramref name="value"/> the shape allows but the contract does not: a null entry of
    /// a list or map, which the rules would meet later (a null name form in name screening). Null when there is none.
    /// </summary>
    public static string? Invalid(object? value, string path = "$")
    {
        switch (value)
        {
            case null or string or Enum:
                return null;
            case System.Collections.IDictionary map:
                return InvalidEntry(map, path);
            case System.Collections.IEnumerable items:
                return InvalidItem(items, path);
        }
        // Only the properties the wire carries, by their wire names; a type read by a converter of its own (a date) has none.
        var info = Wire.GetTypeInfo(value.GetType());
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        foreach (var property in info.Properties)
            if (property.Get is { } get && Invalid(get(value), $"{path}.{property.Name}") is { } at) return at;
        return null;
    }

    // The first entry of a map that is null or holds a null entry of its own, by its key.
    private static string? InvalidEntry(System.Collections.IDictionary map, string path)
    {
        foreach (System.Collections.DictionaryEntry entry in map)
            if ((entry.Value is null ? $"{path}[{entry.Key}]" : Invalid(entry.Value, $"{path}[{entry.Key}]")) is { } at) return at;
        return null;
    }

    // The first item of a list that is null or holds a null entry of its own, by its index.
    private static string? InvalidItem(System.Collections.IEnumerable items, string path)
    {
        var i = 0;
        foreach (var item in items)
        {
            var itemPath = $"{path}[{i++.ToString(CultureInfo.InvariantCulture)}]";
            if ((item is null ? itemPath : Invalid(item, itemPath)) is { } at) return at;
        }
        return null;
    }

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static readonly HashSet<string> ReaderNames = [StageReaderNames.Rules, StageReaderNames.Classifier, StageReaderNames.LanguageModel, StageReaderNames.SecondLook];

    /// <summary>A code of <paramref name="kind"/> in the catalog (GET /api/codes), or none.</summary>
    private static bool Known(string? code, string kind) => code is null || (Aml.Core.Codes.CodeCatalog.All.TryGetValue(code, out var entry) && entry.Kind == kind);

    /// <summary>
    /// The path of the first value of a stage reading made on the platform that it cannot have given for these texts
    /// (each in the form sent; the readers read them in their reading fold): a basis that is not a LEGAL_STAGE_BASIS code; a
    /// reason code the stage reading never gives (<see cref="NewsStages.ReasonCodes"/>); a reader of another name; an item
    /// number outside the texts; a reader's basis, pattern or
    /// outcome that is not its catalog kind's; a quote marked as found in the text (<see cref="StageReaderResult.QuoteInText"/>)
    /// that is not (<see cref="NewsStages.QuoteFound"/>). Null when there is none.
    /// </summary>
    public static string? StageUnfaithful(string? basis, IReadOnlyList<string> codes, IReadOnlyList<StageReaderResult>? readers, IReadOnlyList<string> texts,
        string basisPath, string codesPath, string readersPath)
    {
        if (!Known(basis, "LEGAL_STAGE_BASIS")) return basisPath;
        for (var k = 0; k < codes.Count; k++)
            if (!NewsStages.ReasonCodes.Contains(codes[k])) return $"{codesPath}[{N(k)}]";
        for (var k = 0; k < (readers?.Count ?? 0); k++)
        {
            var r = readers![k];
            var at = $"{readersPath}[{N(k)}]";
            if (!ReaderNames.Contains(r.Reader)) return $"{at}.reader";
            if (r.Item is < 1 || r.Item > texts.Count) return $"{at}.item";
            if (!Known(r.Basis, "LEGAL_STAGE_BASIS")) return $"{at}.basis";
            if (!Known(r.Pattern, "STAGE_SECOND_LOOK_PATTERN")) return $"{at}.pattern";
            if (!Known(r.Outcome, "STAGE_SECOND_LOOK_OUTCOME")) return $"{at}.outcome";
            // The item's text; without an item number (one text, as the reading gives it), any of the texts.
            if (r.QuoteInText == true && (r.Quote is not { } quote || !(r.Item is { } item ? [texts[item - 1]] : texts).Any(t => NewsStages.QuoteFound(quote, t))))
                return $"{at}.quote";
        }
        return null;
    }

    /// <summary>The path of the first event whose quote is not a span of <paramref name="text"/> (already in its reading
    /// fold; a rule's quote cut at its limit ends with an ellipsis) or whose actor is not written in it; null when none.</summary>
    public static string? EventsUnfaithful(IEnumerable<NewsEvent> events, string text, string path)
    {
        foreach (var (e, i) in events.Select((x, i) => (x, i)))
        {
            if (!InText(e.Quote, text)) return $"{path}[{N(i)}].quote";
            if (e.Actor is { } actor && !Written(actor, text)) return $"{path}[{N(i)}].actor";
        }
        return null;
    }

    /// <summary>The path of the first value of a news models' readout that it cannot have read from <paramref name="text"/>
    /// (in its reading fold): an entity's name or other form not written in it (an entity named by the merged masked form of
    /// its forms stands for one of them), a mention count below one, an event quote not a span of it, a probability outside
    /// [0, 1]. Null when there is none.</summary>
    public static string? ModelUnfaithful(NewsModelReadout? model, string text, string path)
    {
        foreach (var (entity, e) in (model?.Entities ?? []).Select((x, i) => (x, i)))
            if (EntityUnfaithful(entity, text, $"{path}.entities[{N(e)}]") is { } wrong) return wrong;
        return null;
    }

    // The path of the first value of one entity of the readout that it cannot have read from the text; null when none.
    private static string? EntityUnfaithful(NewsModelEntity entity, string text, string at)
    {
        if (!Written(entity.Name, text) && !entity.OtherForms.Any(f => Written(f, text) && CjkText.MaskedForm(f) == entity.Name)) return $"{at}.name";
        if (entity.OtherForms.Select((f, k) => (f, k)).FirstOrDefault(x => !Written(x.f, text)) is { f: not null } form) return $"{at}.otherForms[{N(form.k)}]";
        if (entity.Mentions < 1) return $"{at}.mentions";
        foreach (var (v, k) in entity.Events.Select((x, k) => (x, k)))
        {
            if (!InText(v.Quote, text)) return $"{at}.events[{N(k)}].quote";
            if (v.Probability is < 0 or > 1 || double.IsNaN(v.Probability)) return $"{at}.events[{N(k)}].probability";
        }
        return null;
    }

    public static bool InText(string quote, string text) =>
        quote.Length > 0 && (text.Contains(quote, StringComparison.Ordinal) || (quote.Length > 1 && quote[^1] == '…' && text.Contains(quote[..^1], StringComparison.Ordinal)));

    /// <summary>A name written in the text (a Profile name is matched ignoring case, as the digest matches it).</summary>
    public static bool Written(string name, string text) => name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);

    /// <summary>A request to <paramref name="path"/> under the platform's root, with <paramref name="json"/> as its body when given.</summary>
    public static HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var message = new HttpRequestMessage(method, path);
        if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    /// <summary>Sends <paramref name="message"/> and gives the status of a success and its JSON; with
    /// <paramref name="bodilessAnswer"/>, that status (below 500) is an answer of its own too, its body not read (null): a 404
    /// on getDocument is no such page, a 424 on searchWeb the platform's provider at fault.</summary>
    /// <param name="observe">Told the HTTP status (null with none) and the elapsed time of the call, whatever its outcome.</param>
    /// <exception cref="PlatformUnavailableException">Unreachable, past <paramref name="timeout"/>, a 5xx, 408 or 429, or a
    /// success that is not JSON (something between the hosts answered, not the platform).</exception>
    /// <exception cref="PlatformRequestRejectedException">Any other status that is not success (400: a defect of this client; a 3xx).</exception>
    public static async Task<(HttpStatusCode Status, JsonDocument? Answer)> SendAsync(HttpClient http, HttpRequestMessage message, TimeSpan timeout, TimeProvider clock,
        Action<int?, TimeSpan>? observe, CancellationToken ct, HttpStatusCode? bodilessAnswer = null)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var started = clock.GetTimestamp();
        int? status = null;
        try
        {
            using var response = await Send(http, message, linked.Token, ct).ConfigureAwait(false);
            status = (int)response.StatusCode;
            if (response.StatusCode is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
                throw new PlatformUnavailableException($"The platform answered {status}.");
            if (response.StatusCode == bodilessAnswer) return (response.StatusCode, null);
            if (!response.IsSuccessStatusCode)
                throw new PlatformRequestRejectedException($"The platform refused the request with {status}.");
            string answer;
            try
            {
                answer = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
            {
                throw new PlatformUnavailableException("The platform's answer was cut off.", e);
            }
            return (response.StatusCode, Json(response.Content.Headers.ContentType?.MediaType, answer));
        }
        finally
        {
            observe?.Invoke(status, clock.GetElapsedTime(started));
        }
    }

    /// <summary>The answer's schemaVersion, refused unless it is <paramref name="current"/>: a newer one is not half-read.</summary>
    public static void RequireSchemaVersion(JsonElement root, int current)
    {
        // A quoted numeral is no version (TryGetInt32 would throw on a string, not refuse it).
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new InvalidDataException(version > current
                ? $"The platform answered schemaVersion {version.ToString(CultureInfo.InvariantCulture)}; this client reads {current.ToString(CultureInfo.InvariantCulture)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }

    /// <summary>
    /// A streamed answer's response, its body not read: the status mapped as <see cref="SendAsync"/> maps it, and a success that
    /// is not 200 or not of <paramref name="mediaType"/> refused (another status a defect, another media type something other
    /// than the platform: unavailable). The caller reads the body under <paramref name="linked"/> and disposes the response.
    /// </summary>
    /// <param name="seen">Told the status as soon as it is known (the caller observes it with the call's duration).</param>
    public static async Task<HttpResponseMessage> SendStreamedAsync(HttpClient http, HttpRequestMessage message, string mediaType, Action<int> seen,
        CancellationToken linked, CancellationToken ct)
    {
        var response = await Send(http, message, linked, ct, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        try
        {
            var status = (int)response.StatusCode;
            seen(status);
            if (response.StatusCode is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
                throw new PlatformUnavailableException($"The platform answered {status}.");
            if (!response.IsSuccessStatusCode)
                throw new PlatformRequestRejectedException($"The platform refused the request with {status}.");
            if (response.StatusCode != HttpStatusCode.OK)
                throw new InvalidDataException($"The platform answered with {status}; the contract answers 200.");
            if (!string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
                throw new PlatformUnavailableException($"Something other than the platform answered: the answer is not {mediaType}.");
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    // The caller's cancellation passes as OperationCanceledException; everything else that kept the answer away is unavailability.
    private static async Task<HttpResponseMessage> Send(HttpClient http, HttpRequestMessage message, CancellationToken linked, CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            return await http.SendAsync(message, completion, linked).ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new PlatformUnavailableException("The platform did not answer within the timeout.", e);
        }
        catch (HttpRequestException e) when (!ct.IsCancellationRequested)
        {
            throw new PlatformUnavailableException($"The platform could not be reached ({e.HttpRequestError}).", e);
        }
    }

    // A success that is not JSON (a proxy's page) did not come from the platform: unavailable. JSON of another shape, version
    // or count did: a defect, refused by the caller.
    private static JsonDocument Json(string? mediaType, string answer)
    {
        if (mediaType is null || !(mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
            throw new PlatformUnavailableException("Something other than the platform answered: the answer is not JSON.");
        try
        {
            return JsonDocument.Parse(answer);
        }
        catch (JsonException e)
        {
            throw new PlatformUnavailableException("Something other than the platform answered: the answer does not parse as JSON.", e);
        }
    }
}
