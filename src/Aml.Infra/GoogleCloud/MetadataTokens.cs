namespace Aml.Infra.GoogleCloud;

/// <summary>On Google Cloud: the tokens of the service account the process runs as, from the metadata server.</summary>
public sealed class MetadataTokens(HttpClient http, TimeProvider clock) : GoogleTokens(http, clock)
{
    /// <summary>A client of its own: the server is link-local, and a proxy would be given the token.</summary>
    public const string HttpClientName = "aml-google-metadata";

    private const string Account = "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/";

    private protected override async Task<GoogleToken> ObtainAccessAsync() => GoogleToken.OAuth(await AskAsync("token").ConfigureAwait(false), Now);

    private protected override async Task<GoogleToken> ObtainIdentityAsync(string audience) =>
        GoogleToken.Identity((await AskAsync($"identity?audience={Uri.EscapeDataString(audience)}&format=full").ConfigureAwait(false)).Trim());

    private Task<string> AskAsync(string what) =>
        AnswerAsync(() => new HttpRequestMessage(HttpMethod.Get, Account + what) { Headers = { { "Metadata-Flavor", "Google" } } });
}
