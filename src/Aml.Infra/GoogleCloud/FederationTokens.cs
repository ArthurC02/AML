using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Aml.Infra.GoogleCloud;

/// <summary>On the bank's cluster (workload identity federation): the cluster's own token is exchanged for a federated one, which
/// may act as one service account; no key is stored anywhere.</summary>
public sealed class FederationTokens(HttpClient http, TimeProvider clock, FederationSettings settings) : GoogleTokens(http, clock)
{
    private const string CloudPlatform = "https://www.googleapis.com/auth/cloud-platform";

    private protected override async Task<GoogleToken> ObtainAccessAsync() =>
        GoogleToken.Impersonated(await ImpersonateAsync("generateAccessToken", new { scope = new[] { CloudPlatform } }).ConfigureAwait(false));

    private protected override async Task<GoogleToken> ObtainIdentityAsync(string audience) =>
        GoogleToken.ImpersonatedIdentity(await ImpersonateAsync("generateIdToken", new { audience, includeEmail = true }).ConfigureAwait(false));

    private async Task<string> ImpersonateAsync(string method, object body)
    {
        var federated = await ExchangeAsync().ConfigureAwait(false);
        return await AnswerAsync(() =>
        {
            var request = Post($"https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/{settings.ServiceAccount}:{method}", body);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", federated.Value);
            return request;
        }).ConfigureAwait(false);
    }

    // Without an Authorization header, which the exchange may refuse.
    private async Task<GoogleToken> ExchangeAsync()
    {
        var subjectToken = await SubjectTokenAsync().ConfigureAwait(false);
        return GoogleToken.OAuth(await AnswerAsync(() => Post("https://sts.googleapis.com/v1/token", new
        {
            grantType = "urn:ietf:params:oauth:grant-type:token-exchange",
            audience = settings.Audience,
            scope = CloudPlatform,
            requestedTokenType = "urn:ietf:params:oauth:token-type:access_token",
            subjectToken,
            subjectTokenType = "urn:ietf:params:oauth:token-type:jwt",
        })).ConfigureAwait(false), Now);
    }

    // Read each time: the cluster replaces the file's token before it expires.
    private async Task<string> SubjectTokenAsync()
    {
        try
        {
            return (await File.ReadAllTextAsync(settings.TokenFile).ConfigureAwait(false)).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new GoogleApiException(null, "The file GoogleCloud:Federation:TokenFile names could not be read.", e);
        }
    }

    private static HttpRequestMessage Post(string url, object body) =>
        new(HttpMethod.Post, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
}
