namespace Aml.Infra.GoogleCloud;

public sealed class MetadataTokens(HttpClient http, TimeProvider clock) : GoogleTokens(http, clock)
{
    public const string HttpClientName = "aml-google-metadata";

    private const string Account = "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/";

    private protected override async Task<GoogleToken> ObtainAccessAsync() => GoogleToken.OAuth(await AskAsync("token").ConfigureAwait(false), Now);

    private protected override async Task<GoogleToken> ObtainIdentityAsync(string audience) =>
        GoogleToken.Identity((await AskAsync($"identity?audience={Uri.EscapeDataString(audience)}&format=full").ConfigureAwait(false)).Trim());

    private Task<string> AskAsync(string what) =>
        AnswerAsync(() => new HttpRequestMessage(HttpMethod.Get, Account + what) { Headers = { { "Metadata-Flavor", "Google" } } });
}
