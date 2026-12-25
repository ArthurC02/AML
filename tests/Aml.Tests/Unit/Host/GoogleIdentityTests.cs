using System.Net;
using Aml.Core.SharedKernel;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Host;

/// <summary>The host's Google identity (platform-contract.md#operating-it): what the metadata server is asked, the federation's
/// settings, and the header each platform call carries. Nothing reaches Google.</summary>
[Unit(typeof(MetadataTokens), typeof(FederationSettings), typeof(PlatformIdentity))]
public class GoogleIdentityTests
{
    private const string Account = "http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/";
    private const string Provider = "//iam.googleapis.com/projects/123/locations/global/workloadIdentityPools/bank/providers/cluster";
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private static async Task<string> Ask(PlatformStub server, Func<IGoogleTokens, Task<string>> ask)
    {
        using var http = new HttpClient(server, disposeHandler: false);
        using var tokens = new MetadataTokens(http, new ManualTimeProvider(T0));
        return await ask(tokens);
    }

    private static void SentOnlyTheFlavor(PlatformStub server, string url)
    {
        var (request, body) = Assert.Single(server.Sent);
        Assert.Equal((HttpMethod.Get, url, ""), (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Metadata-Flavor: Google"], request.Headers.Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
    }

    [Fact]
    public async Task An_access_token_is_asked_of_the_metadata_server()
    {
        using var server = PlatformStub.Replying(HttpStatusCode.OK, """{"access_token":"ya29.x","expires_in":3599,"token_type":"Bearer"}""");

        Assert.Equal("ya29.x", await Ask(server, t => t.AccessAsync(TestContext.Current.CancellationToken)));
        SentOnlyTheFlavor(server, Account + "token");
    }

    [Fact]
    public async Task An_identity_token_is_asked_for_its_audience_escaped()
    {
        var jwt = TestJwt.Expiring(T0.AddHours(1));
        using var server = PlatformStub.Replying(HttpStatusCode.OK, jwt + "\n", "text/html");

        Assert.Equal(jwt, await Ask(server, t => t.IdentityAsync("https://platform.test/a?b&c", TestContext.Current.CancellationToken)));
        SentOnlyTheFlavor(server, Account + "identity?audience=https%3A%2F%2Fplatform.test%2Fa%3Fb%26c&format=full");
    }

    [Theory]
    [InlineData(null, null, null, "none")]
    [InlineData("", "", "", "none")]
    [InlineData(Provider, "/var/token", "bank@p-1.iam.gserviceaccount.com", "read")]
    [InlineData(null, "/SECRET", null, "GoogleCloud:Federation:Audience must be the workload identity provider's full name, starting //iam.googleapis.com/projects/.")]
    [InlineData("https:" + Provider, "/SECRET", "bank@p.x", "GoogleCloud:Federation:Audience must be the workload identity provider's full name, starting //iam.googleapis.com/projects/.")]
    [InlineData(Provider + "\n", "/SECRET", "bank@p.x", "GoogleCloud:Federation:Audience must be the workload identity provider's full name, starting //iam.googleapis.com/projects/.")]
    [InlineData(Provider, " ", "bank@p.x", "GoogleCloud:Federation:Audience is set but GoogleCloud:Federation:TokenFile is not.")]
    [InlineData(Provider, "/SECRET", null, "GoogleCloud:Federation:ServiceAccount must be a service account's email address.")]
    [InlineData(Provider, "/SECRET", "SECRET", "GoogleCloud:Federation:ServiceAccount must be a service account's email address.")]
    [InlineData(Provider, "/SECRET", "a@b/../SECRET", "GoogleCloud:Federation:ServiceAccount must be a service account's email address.")]
    public void Federation_settings_are_read_whole_or_stop_the_start_naming_the_setting(string? audience, string? file, string? account, string expected)
    {
        FederationSettings? read = null;
        var thrown = Record.Exception(() => read = FederationSettings.Read(audience, file, account));

        Assert.Equal(expected, thrown?.Message ?? (read is null ? "none" : "read"));
        if (expected == "read") Assert.Equal(new FederationSettings(audience!, file!, account!), read);
    }

    private static HttpClient Bank(PlatformStub platform, Func<CancellationToken, Task<string>> token, List<string> failed) =>
        new(new PlatformIdentity(token, failed.Add) { InnerHandler = platform }) { BaseAddress = new Uri("https://platform.test/") };

    private static async Task Call(HttpClient http, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, "v1/searches", "{}");
        var (_, answer) = await PlatformCall.SendAsync(http, message, TimeSpan.FromSeconds(30), new ManualTimeProvider(T0), null, ct);
        answer!.Dispose();
    }

    [Fact]
    public async Task A_platform_call_carries_the_identity_token_and_nothing_else_new()
    {
        var failed = new List<string>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, "{}");
        using var http = Bank(platform, _ => Task.FromResult("a.b.c"), failed);

        await Call(http, TestContext.Current.CancellationToken);

        Assert.Equal(["Accept: application/json", "Authorization: Bearer a.b.c"], Assert.Single(platform.Sent).Request.Headers.Select(h => $"{h.Key}: {string.Join(",", h.Value)}"));
        Assert.Empty(failed);
    }

    [Fact]
    public async Task Without_a_token_nothing_is_sent_and_the_platform_is_unavailable()
    {
        var failed = new List<string>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, "{}");
        using var http = Bank(platform, _ => throw new GoogleApiException(HttpStatusCode.Forbidden, "Google answered 403."), failed);

        var thrown = await Assert.ThrowsAsync<PlatformUnavailableException>(() => Call(http, TestContext.Current.CancellationToken));

        Assert.Equal("No identity token for the platform could be obtained.", thrown.Message);
        Assert.Equal(["Google answered 403."], failed);
        Assert.Empty(platform.Sent);
    }

    [Fact]
    public async Task The_caller_s_cancellation_while_a_token_is_obtained_is_its_own()
    {
        var failed = new List<string>();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        using var http = Bank(PlatformStub.Replying(HttpStatusCode.OK, "{}"), Task.FromCanceled<string>, failed);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Call(http, cancel.Token));
        Assert.Empty(failed);
    }
}
