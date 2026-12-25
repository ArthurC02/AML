using System.Text;
using Aml.Infra.Net;

namespace Aml.Infra.GoogleCloud;

/// <summary>Each token kept until shortly before it expires and obtained once however many callers wait for it; a source of
/// tokens says only how one is obtained.</summary>
public abstract class GoogleTokens(HttpClient http, TimeProvider clock) : IGoogleTokens, IDisposable
{
    // Under the five minutes before expiry in which the metadata server gives a new token instead of the one it holds.
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(3);

    // One request's, its retries and its answer's body included: every later caller waits for the one under way.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private const int MaxAnswerBytes = 64 * 1024;

    // The access token's key: no audience is blank.
    private const string Access = "";

    private readonly GoogleRequests requests = new(http, clock);

    private readonly SemaphoreSlim gate = new(1, 1);

    private readonly Dictionary<string, Task<GoogleToken>> kept = new(StringComparer.Ordinal);

    private protected DateTimeOffset Now => clock.GetUtcNow();

    public Task<string> AccessAsync(CancellationToken ct) => ValueAsync(Access, ObtainAccessAsync, ct);

    public Task<string> IdentityAsync(string audience, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        return ValueAsync(audience, () => ObtainIdentityAsync(audience), ct);
    }

    // No cancellation: the answer is every waiting caller's, not only the first's.
    private protected abstract Task<GoogleToken> ObtainAccessAsync();

    private protected abstract Task<GoogleToken> ObtainIdentityAsync(string audience);

    private async Task<string> ValueAsync(string key, Func<Task<GoogleToken>> obtain, CancellationToken ct) =>
        (await Current(key, obtain).WaitAsync(ct).ConfigureAwait(false)).Value;

    // The gate covers the choice of the task, never its wait.
    private Task<GoogleToken> Current(string key, Func<Task<GoogleToken>> obtain)
    {
        gate.Wait();
        try
        {
            return kept.TryGetValue(key, out var token) && Usable(token) ? token : kept[key] = obtain();
        }
        finally
        {
            gate.Release();
        }
    }

    private bool Usable(Task<GoogleToken> token) => !token.IsCompleted || (token.IsCompletedSuccessfully && Now < token.Result.Expires - Margin);

    private protected async Task<string> AnswerAsync(Func<HttpRequestMessage> request)
    {
        using var deadline = new CancellationTokenSource(Limit, clock);
        try
        {
            using var answer = await requests.SendAsync(() => Task.FromResult(request()), [], deadline.Token).ConfigureAwait(false);
            var bytes = await Replies.ReadAtMost(answer, MaxAnswerBytes, deadline.Token).ConfigureAwait(false);
            return bytes is null ? "" : Encoding.UTF8.GetString(bytes);
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException)
        {
            throw new GoogleApiException(null, "Google's answer was cut off or did not come in time.", e);
        }
    }

    public void Dispose()
    {
        gate.Dispose();
        GC.SuppressFinalize(this);
    }
}
