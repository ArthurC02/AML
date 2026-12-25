using System.Net;

namespace Aml.Infra.GoogleCloud;

/// <summary>The bounded retry every request to Google shares, one that carries a token and one that obtains it.</summary>
internal sealed class GoogleRequests(HttpClient http, TimeProvider clock)
{
    private static readonly TimeSpan[] Waits = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    /// <inheritdoc cref="GoogleApi.SendAsync"/>
    public async Task<HttpResponseMessage> SendAsync(Func<Task<HttpRequestMessage>> request, HttpStatusCode[] expects, CancellationToken ct)
    {
        HttpResponseMessage? answer = null;
        for (var waited = 0; answer is null; waited++) answer = await AttemptAsync(request, expects, waited, ct).ConfigureAwait(false);
        return answer;
    }

    // Null: worth another attempt, which the last one never says.
    private async Task<HttpResponseMessage?> AttemptAsync(Func<Task<HttpRequestMessage>> request, HttpStatusCode[] expects, int waited, CancellationToken ct)
    {
        if (waited > 0) await Task.Delay(Waits[waited - 1], clock, ct).ConfigureAwait(false);
        var last = waited == Waits.Length;
        using var message = await request().ConfigureAwait(false);
        HttpResponseMessage answer;
        try
        {
            answer = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException)
        {
            return last ? throw new GoogleApiException(null, "Google could not be reached.", e) : null;
        }
        if (answer.IsSuccessStatusCode || expects.Contains(answer.StatusCode)) return answer;
        var status = answer.StatusCode;
        answer.Dispose();
        if (!last && status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError) return null;
        throw new GoogleApiException(status, $"Google answered {(int)status}.");
    }
}
