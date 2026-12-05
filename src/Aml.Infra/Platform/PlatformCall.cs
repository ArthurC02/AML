using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aml.Core.Cases;
using Aml.Core.Screening;
using Aml.Core.Screening.Stage;

namespace Aml.Infra.Platform;

/// <summary>
/// One call of the bank side's clients to the platform (platform-contract.md), whichever the operation: the request with
/// <c>Accept</c>, <c>traceparent</c> from the current activity and nothing else; one overall timeout; the answer's status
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
    /// never a number, a numeral or a comma list of names, all of which the Case's own JSON reads.
    /// </summary>
    public static readonly JsonSerializerOptions Wire = CreateWire();

    private static JsonSerializerOptions CreateWire()
    {
        var o = new JsonSerializerOptions(CaseJson.Options) { PropertyNameCaseInsensitive = false, AllowDuplicateProperties = false };
        o.Converters.Clear();
        o.Converters.Add(new ExactEnums());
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
    }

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
                foreach (System.Collections.DictionaryEntry entry in map)
                    if ((entry.Value is null ? $"{path}[{entry.Key}]" : Invalid(entry.Value, $"{path}[{entry.Key}]")) is { } at) return at;
                return null;
            case System.Collections.IEnumerable items:
                var i = 0;
                foreach (var item in items)
                {
                    var itemPath = $"{path}[{i++.ToString(CultureInfo.InvariantCulture)}]";
                    if ((item is null ? itemPath : Invalid(item, itemPath)) is { } at) return at;
                }
                return null;
        }
        // Only the properties the wire carries, by their wire names; a type read by a converter of its own (a date) has none.
        var info = Wire.GetTypeInfo(value.GetType());
        if (info.Kind != System.Text.Json.Serialization.Metadata.JsonTypeInfoKind.Object) return null;
        foreach (var property in info.Properties)
            if (property.Get is { } get && Invalid(get(value), $"{path}.{property.Name}") is { } at) return at;
        return null;
    }

    /// <summary>A request to <paramref name="path"/> under the platform's root, with <paramref name="json"/> as its body when given.</summary>
    public static HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var message = new HttpRequestMessage(method, path);
        if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C, Id: { } traceParent })
            message.Headers.TryAddWithoutValidation("traceparent", traceParent);
        return message;
    }

    /// <summary>Sends <paramref name="message"/> and gives the status of a success and its JSON; with
    /// <paramref name="notFoundIsAnswer"/>, a 404 is an answer too, without a body (null).</summary>
    /// <param name="observe">Told the HTTP status (null with none) and the elapsed time of the call, whatever its outcome.</param>
    /// <exception cref="PlatformUnavailableException">Unreachable, past <paramref name="timeout"/>, a 5xx, 408 or 429, or a
    /// success that is not JSON (something between the hosts answered, not the platform).</exception>
    /// <exception cref="PlatformRequestRejectedException">Any other status that is not success (400: a defect of this client; a 3xx).</exception>
    public static async Task<(HttpStatusCode Status, JsonDocument? Answer)> SendAsync(HttpClient http, HttpRequestMessage message, TimeSpan timeout, TimeProvider clock,
        Action<int?, TimeSpan>? observe, CancellationToken ct, bool notFoundIsAnswer = false)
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
            if (notFoundIsAnswer && response.StatusCode == HttpStatusCode.NotFound) return (response.StatusCode, null);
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
        var version = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var v) && v.TryGetInt32(out var n) ? n : 0;
        if (version != current)
            throw new InvalidDataException(version > current
                ? $"The platform answered schemaVersion {version.ToString(CultureInfo.InvariantCulture)}; this client reads {current.ToString(CultureInfo.InvariantCulture)} and refuses a newer one."
                : "The platform's answer has no valid schemaVersion.");
    }

    // The caller's cancellation passes as OperationCanceledException; everything else that kept the answer away is unavailability.
    private static async Task<HttpResponseMessage> Send(HttpClient http, HttpRequestMessage message, CancellationToken linked, CancellationToken ct)
    {
        try
        {
            return await http.SendAsync(message, HttpCompletionOption.ResponseContentRead, linked).ConfigureAwait(false);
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
