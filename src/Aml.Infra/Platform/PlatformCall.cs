using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Aml.Core.SharedKernel;

namespace Aml.Infra.Platform;

internal sealed record PlatformOperation(string Name, int SchemaVersion, Func<HttpStatusCode, string?, Exception?>? Refusal = null, string? NullableItems = null, bool MayBeAbsent = false);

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

    internal async Task<T?> AskAsync<T>(HttpRequestMessage message, PlatformOperation operation, Action<int?, TimeSpan>? observe, CancellationToken ct) where T : class
    {
        using var deadline = new CancellationTokenSource(timeout, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        using var observation = new Observation(clock, observe);
        using var response = await Send(message, HttpCompletionOption.ResponseContentRead, linked.Token, ct).ConfigureAwait(false);
        observation.Status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && operation.Refusal?.Invoke(response.StatusCode, Code(body)) is { } refused) throw refused;
        if (operation.MayBeAbsent && response.StatusCode == HttpStatusCode.NotFound) return null;
        RequireOk(response, "application/json");
        using var answer = Json(body);
        return PlatformAnswer.Read<T>(answer, operation);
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

    private static void RequireOk(HttpResponseMessage response, string mediaType)
    {
        var status = response.StatusCode;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new PlatformUnavailableException($"The platform refused this host's identity with {(int)status}.");
        if (status is >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
            throw new PlatformUnavailableException($"The platform answered {(int)status}.");
        if (!response.IsSuccessStatusCode) throw new PlatformRequestRejectedException($"The platform refused the request with {(int)status}.");
        if (status != HttpStatusCode.OK) throw new PlatformUnavailableException($"The platform answered with {(int)status}; the contract answers 200.");
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
            throw new PlatformUnavailableException($"Something other than the platform answered: the answer is not {mediaType}.");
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
        observation.Status = (int)response.StatusCode;
        try
        {
            RequireOk(response, mediaType);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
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

    internal static JsonDocument Json(string answer)
    {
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
