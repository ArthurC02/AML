using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Infra.Platform;

internal sealed record PlatformOperation(string Name, Func<HttpStatusCode, string?, Exception?>? Refusal = null);

public sealed class PlatformCall(HttpClient http, TimeSpan timeout, TimeProvider clock)
{
    internal TimeSpan Timeout => timeout;

    internal TimeProvider Clock => clock;

    internal static HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var message = new HttpRequestMessage(method, path);
        if (json is not null) message.Content = new StringContent(json, Encoding.UTF8, "application/json");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    internal async Task<(HttpStatusCode Status, JsonDocument? Answer)> SendAsync(HttpRequestMessage message, Action<int?, TimeSpan>? observe, CancellationToken ct,
        HttpStatusCode? bodilessAnswer = null)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        using var observation = new Observation(clock, observe);
        using var response = await Send(message, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
        observation.Status = (int)response.StatusCode;
        RequireAvailable(response.StatusCode);
        if (response.StatusCode == bodilessAnswer) return (response.StatusCode, null);
        RequireAccepted(response);
        var answer = await BodyAsync(() => response.Content.ReadAsStringAsync(linked.Token), ct).ConfigureAwait(false);
        return (response.StatusCode, Json(response.Content.Headers.ContentType?.MediaType, answer));
    }

    internal async Task<JsonDocument> HeadAsync(HttpRequestMessage message, PlatformOperation operation, Action<int?, TimeSpan>? observe, CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        using var observation = new Observation(clock, observe);
        using var response = await Send(message, HttpCompletionOption.ResponseHeadersRead, linked.Token, ct).ConfigureAwait(false);
        observation.Status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode && operation.Refusal is not null
            && operation.Refusal(response.StatusCode, Code(await BodyAsync(() => response.Content.ReadAsStringAsync(linked.Token), ct).ConfigureAwait(false))) is { } refused) throw refused;
        RequireAvailable(response.StatusCode);
        RequireAccepted(response);
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered {operation.Name} with {(int)response.StatusCode}; the contract answers 200.");
        var head = await BodyAsync(() => FirstLineAsync(response, linked.Token), ct).ConfigureAwait(false);
        return Json(response.Content.Headers.ContentType?.MediaType, head);
    }

    private static async Task<string> FirstLineAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), Encoding.UTF8);
        return await reader.ReadLineAsync(ct).ConfigureAwait(false) ?? "";
    }

    private static string? Code(string problem)
    {
        try
        {
            using var read = JsonDocument.Parse(problem);
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!.Split('/')[^1] : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void RequireAccepted(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode) throw new PlatformRequestRejectedException($"The platform refused the request with {(int)response.StatusCode}.");
    }

    private static async Task<string> BodyAsync(Func<Task<string>> read, CancellationToken ct)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
        {
            throw new PlatformUnavailableException("The platform's answer was cut off.", e);
        }
    }

    private static void RequireAvailable(HttpStatusCode status)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new PlatformUnavailableException($"The platform refused this host's identity with {(int)status}.");
        if (status is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
            throw new PlatformUnavailableException($"The platform answered {(int)status}.");
    }

    internal sealed class Observation(TimeProvider clock, Action<int?, TimeSpan>? observe) : IDisposable
    {
        private readonly long started = clock.GetTimestamp();

        public int? Status { get; set; }

        public void Dispose() => observe?.Invoke(Status, clock.GetElapsedTime(started));
    }

    internal async Task<HttpResponseMessage> SendStreamedAsync(HttpRequestMessage message, string mediaType, Observation observation,
        CancellationToken linked, CancellationToken ct)
    {
        var response = await Send(message, HttpCompletionOption.ResponseHeadersRead, linked, ct).ConfigureAwait(false);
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
        RequireAvailable(response.StatusCode);
        RequireAccepted(response);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException($"The platform answered with {status}; the contract answers 200.");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
            throw new PlatformUnavailableException($"Something other than the platform answered: the answer is not {mediaType}.");
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage message, HttpCompletionOption completion, CancellationToken linked, CancellationToken ct)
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

    private static readonly string[] JsonTypes = ["application/json", "application/x-ndjson"];

    private static JsonDocument Json(string? mediaType, string answer)
    {
        if (mediaType is null || !(JsonTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase) || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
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
