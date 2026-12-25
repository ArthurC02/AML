using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Infra.GoogleCloud;

namespace Aml.Tests.Integration.Host;

/// <summary>Workload identity federation (platform-contract.md#operating-it) over a real token file: the exchange, then the service
/// account's token, each request exactly as Google's reference writes it. Nothing reaches Google.</summary>
[Integration(typeof(FederationTokens))]
public sealed class FederationTokensTests : IDisposable
{
    private const string Provider = "//iam.googleapis.com/projects/123/locations/global/workloadIdentityPools/bank/providers/cluster";
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private readonly string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public void Dispose() => File.Delete(file);

    private static PlatformStub Google(string impersonated) => new(request => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(request.RequestUri!.Host == "sts.googleapis.com" ? """{"access_token":"federated","token_type":"Bearer","expires_in":3599}""" : impersonated, Encoding.UTF8, "application/json"),
    });

    private FederationTokens Tokens(PlatformStub google, TimeProvider clock) =>
        new(new HttpClient(google), clock, new FederationSettings(Provider, file, "bank@p-1.iam.gserviceaccount.com"));

    private static void Exchanged((HttpRequestMessage Request, string Body) sent, string subjectToken)
    {
        Assert.Equal((HttpMethod.Post, "https://sts.googleapis.com/v1/token"), (sent.Request.Method, sent.Request.RequestUri!.AbsoluteUri));
        Assert.Empty(sent.Request.Headers); // Google's reference: no Authorization on the exchange
        Same($$"""
            {"grantType":"urn:ietf:params:oauth:grant-type:token-exchange","audience":"{{Provider}}","scope":"https://www.googleapis.com/auth/cloud-platform",
             "requestedTokenType":"urn:ietf:params:oauth:token-type:access_token","subjectToken":"{{subjectToken}}","subjectTokenType":"urn:ietf:params:oauth:token-type:jwt"}
            """, sent.Body);
    }

    private static void Impersonated((HttpRequestMessage Request, string Body) sent, string method, string body)
    {
        Assert.Equal((HttpMethod.Post, $"https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/bank@p-1.iam.gserviceaccount.com:{method}"), (sent.Request.Method, sent.Request.RequestUri!.AbsoluteUri));
        Assert.Equal(["Authorization: Bearer federated"], sent.Request.Headers.Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
        Same(body, sent.Body);
    }

    private static void Same(string expected, string body) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(body)), body);

    [Fact]
    public async Task An_identity_token_is_the_service_account_s_for_the_audience()
    {
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(file, "cluster-1\n", ct);
        var jwt = TestJwt.Expiring(T0.AddHours(1));
        using var google = Google($$"""{"token":"{{jwt}}"}""");
        using var tokens = Tokens(google, new ManualTimeProvider(T0));

        Assert.Equal(jwt, await tokens.IdentityAsync("https://platform.test", ct));

        Assert.Equal(2, google.Sent.Count);
        Exchanged(google.Sent[0], "cluster-1");
        Impersonated(google.Sent[1], "generateIdToken", """{"audience":"https://platform.test","includeEmail":true}""");
    }

    // The cluster replaces the file's token: the next exchange carries the one there then.
    [Fact]
    public async Task An_access_token_is_obtained_again_with_the_file_s_token_of_that_time()
    {
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(file, "cluster-1", ct);
        var clock = new ManualTimeProvider(T0);
        using var google = Google("""{"accessToken":"ya29.x","expireTime":"2026-12-24T01:00:00Z"}""");
        using var tokens = Tokens(google, clock);

        Assert.Equal("ya29.x", await tokens.AccessAsync(ct));
        await File.WriteAllTextAsync(file, "cluster-2", ct);
        clock.Advance(TimeSpan.FromMinutes(56));
        await tokens.AccessAsync(ct);
        Assert.Equal(2, google.Sent.Count);
        clock.Advance(TimeSpan.FromMinutes(1));
        await tokens.AccessAsync(ct);

        Assert.Equal(4, google.Sent.Count);
        Exchanged(google.Sent[0], "cluster-1");
        Impersonated(google.Sent[1], "generateAccessToken", """{"scope":["https://www.googleapis.com/auth/cloud-platform"]}""");
        Exchanged(google.Sent[2], "cluster-2");
    }
}
