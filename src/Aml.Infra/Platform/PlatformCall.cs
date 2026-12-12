using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Contracts.Json;
using Aml.Core.SharedKernel;

namespace Aml.Infra.Platform;

/// <summary>One call of the bank's clients to the platform (platform-contract.md). No trace context: a trace id shared by a
/// Case's calls would tie them together on the platform.</summary>
internal static class PlatformCall
{
    /// <summary>AmlJson's options made strict, so what the checks see is what is used: case-exact names, no duplicate, an enum
    /// exactly one of its names, no quoted numeral, no unknown property (a new field comes with a new schemaVersion).</summary>
    public static readonly JsonSerializerOptions Wire = CreateWire();

    /// <summary>Non-ASCII left as UTF-8 (escaping would double a CJK body); safe, as the body is never embedded in HTML or script.</summary>
    public static readonly JsonSerializerOptions Outbound = CreateOutbound();

    private static JsonSerializerOptions CreateWire()
    {
        var o = new JsonSerializerOptions(AmlJson.Options)
        {
            PropertyNameCaseInsensitive = false,
            AllowDuplicateProperties = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        o.Converters.Clear();
        o.Converters.Add(new ExactEnums());
        foreach (var id in AmlJson.Ids) o.Converters.Add(id);
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private static JsonSerializerOptions CreateOutbound()
    {
        var o = new JsonSerializerOptions(AmlJson.Options) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        o.MakeReadOnly(populateMissingResolver: true);
        return o;
    }

    private sealed class ExactEnums : JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(ExactEnum<>).MakeGenericType(typeToConvert))!;
    }

    private sealed class ExactEnum<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly Dictionary<string, T> ByName = Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()), StringComparer.Ordinal);

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && ByName.TryGetValue(reader.GetString()!, out var value) ? value : throw new JsonException();

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()));
    }

    /// <summary>A defect is named by its path only: a parser's message may quote the text.</summary>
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

    /// <summary>The path of the first non-nullable value absent or null (which <see cref="Read{T}"/> would fill with a default),
    /// or a key given twice in different casings (of which the case-exact reading would take one silently).</summary>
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
        return info.Properties.Where(p => p.AssociatedParameter is not null || p.Set is not null)
            .Select(property => Absent(element, property, nullability, path)).FirstOrDefault(at => at is not null);
    }

    private static string? AbsentInItems(JsonElement list, Type itemType, string path) =>
        list.EnumerateArray().Select((item, i) => Absent(item, itemType, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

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

    /// <summary>The path of the first null entry of a list or map, which the rules would meet later.</summary>
    public static string? Invalid(object? value, string path = "$")
    {
        switch (value)
        {
            case null or string or Enum:
                return null;
            case System.Collections.IDictionary map:
                return Entries(map).Select(entry => InvalidEntry(entry.Value, $"{path}[{entry.Key}]")).FirstOrDefault(at => at is not null);
            case System.Collections.IEnumerable items:
                return items.Cast<object?>().Select((item, i) => InvalidEntry(item, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);
        }
        // Only the properties the wire carries, by their wire names; a type read by a converter of its own (a date) has none.
        var info = Wire.GetTypeInfo(value.GetType());
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        return info.Properties.Where(property => property.Get is not null)
            .Select(property => Invalid(property.Get!(value), $"{path}.{property.Name}")).FirstOrDefault(at => at is not null);
    }

    private static string? InvalidEntry(object? entry, string path) => entry is null ? path : Invalid(entry, path);

    // Through IDictionary's own enumerator: a generic dictionary's plain one gives key-value pairs, not entries.
    private static IEnumerable<System.Collections.DictionaryEntry> Entries(System.Collections.IDictionary map)
    {
        foreach (System.Collections.DictionaryEntry entry in map) yield return entry;
    }

    public static HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var message = new HttpRequestMessage(method, path);
        if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    /// <summary><paramref name="bodilessAnswer"/> is an answer of its own, its body not read: a 404 on getDocument, a 424 on
    /// searchWeb. Unreachable, timeout, 5xx, 408, 429 or a non-JSON success is <see cref="PlatformUnavailableException"/>;
    /// any other failure status <see cref="PlatformRequestRejectedException"/>.</summary>
    public static async Task<(HttpStatusCode Status, JsonDocument? Answer)> SendAsync(HttpClient http, HttpRequestMessage message, TimeSpan timeout, TimeProvider clock,
        Action<int?, TimeSpan>? observe, CancellationToken ct, HttpStatusCode? bodilessAnswer = null)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        using var observation = new Observation(clock, observe);
        using var response = await Send(http, message, linked.Token, ct).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        observation.Status = status;
        if (Unavailable(response.StatusCode)) throw new PlatformUnavailableException($"The platform answered {status}.");
        if (response.StatusCode == bodilessAnswer) return (response.StatusCode, null);
        if (!response.IsSuccessStatusCode)
            throw new PlatformRequestRejectedException($"The platform refused the request with {status}.");
        var answer = await BodyAsync(response, linked.Token, ct).ConfigureAwait(false);
        return (response.StatusCode, Json(response.Content.Headers.ContentType?.MediaType, answer));
    }

    private static async Task<string> BodyAsync(HttpResponseMessage response, CancellationToken linked, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(linked).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new PlatformUnavailableException("The platform's answer was cut off.", e);
        }
    }

    private static bool Unavailable(HttpStatusCode status) =>
        status is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

    /// <summary>A call's status, if one came, and its time, given to its observer however the call ends.</summary>
    public sealed class Observation(TimeProvider clock, Action<int?, TimeSpan>? observe) : IDisposable
    {
        private readonly long started = clock.GetTimestamp();

        public int? Status { get; set; }

        public void Dispose() => observe?.Invoke(Status, clock.GetElapsedTime(started));
    }

    /// <summary>A newer version is not half-read.</summary>
    public static void RequireSchemaVersion(JsonElement root, int current)
    {
        // TryGetInt32 would throw on a string, not refuse it.
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new InvalidDataException(version > current
                ? $"The platform answered schemaVersion {version.ToString(CultureInfo.InvariantCulture)}; this client reads {current.ToString(CultureInfo.InvariantCulture)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }

    /// <summary>The body not read: the caller reads it under <paramref name="linked"/> and disposes the response.</summary>
    public static async Task<HttpResponseMessage> SendStreamedAsync(HttpClient http, HttpRequestMessage message, string mediaType, Observation observation,
        CancellationToken linked, CancellationToken ct)
    {
        var response = await Send(http, message, linked, ct, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        try
        {
            RequireStream(response, mediaType, observation);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static void RequireStream(HttpResponseMessage response, string mediaType, Observation observation)
    {
        var status = (int)response.StatusCode;
        observation.Status = status;
        if (Unavailable(response.StatusCode)) throw new PlatformUnavailableException($"The platform answered {status}.");
        if (!response.IsSuccessStatusCode)
            throw new PlatformRequestRejectedException($"The platform refused the request with {status}.");
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException($"The platform answered with {status}; the contract answers 200.");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
            throw new PlatformUnavailableException($"Something other than the platform answered: the answer is not {mediaType}.");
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

    // A success that is not JSON (a proxy's page) did not come from the platform: unavailable, not a defect.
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
