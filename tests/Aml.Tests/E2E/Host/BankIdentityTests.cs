using System.Net;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Host;

/// <summary>How the host composes its Google identity from its settings (cloud-platform.md#settings), and what a caller sees when no
/// token can be had. The tokens' server is a stub; nothing reaches Google.</summary>
[EndToEnd(typeof(PlatformIdentity), typeof(GoogleTokens))]
public sealed class BankIdentityTests
{
    private const string Provider = "//iam.googleapis.com/projects/1/locations/global/workloadIdentityPools/bank/providers/cluster";

    private static async Task With((string Key, string Value)[] settings, Action<IServiceProvider> check)
    {
        await using var bank = new ApiHost();
        await using var host = bank.WithWebHostBuilder(b => Array.ForEach(settings, s => b.UseSetting(s.Key, s.Value)));
        check(host.Services);
    }

    [Fact]
    public async Task The_settings_choose_the_identity_s_source()
    {
        (string, string)[] federated = [.. Called, ("GoogleCloud:Federation:Audience", Provider), ("GoogleCloud:Federation:TokenFile", "/var/token"), ("GoogleCloud:Federation:ServiceAccount", "bank@p.x")];
        await With([Called[0]], s => Assert.Null(s.GetService<IGoogleTokens>()));
        await With(Called, s => Assert.IsType<MetadataTokens>(s.GetRequiredService<IGoogleTokens>()));
        await With(federated, s => Assert.IsType<FederationTokens>(s.GetRequiredService<IGoogleTokens>()));
    }

    [Fact]
    public async Task A_search_on_vertex_takes_the_host_s_identity()
    {
        await With([("Search:Provider", "Vertex"), ("Search:Vertex:Model", "m"), ("Search:Vertex:Location", "asia-east1"), ("GoogleCloud:Project", "p-1"), ("Search:AllowedHosts:0", "news.example.test")], s =>
        {
            Assert.Equal("vertex", s.GetRequiredService<IWebSearch>().Provider);
            Assert.IsType<MetadataTokens>(s.GetRequiredService<IGoogleTokens>());
        });
    }

    [Theory]
    [InlineData("http://platform.test", "https://platform.test", null, "Platform:Audience needs an https Platform:Url: the identity token would cross in the clear.")]
    [InlineData("https://platform.test", " ", null, "Platform:Audience is set but blank.")]
    [InlineData("https://platform.test", "https://platform.test", Provider, "GoogleCloud:Federation:Audience is set but GoogleCloud:Federation:TokenFile is not.")]
    public async Task A_setting_that_cannot_work_stops_the_start(string url, string audience, string? provider, string message)
    {
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            With([("Platform:Url", url), ("Platform:Audience", audience), ("GoogleCloud:Federation:Audience", provider ?? "")], _ => { }));

        Assert.Equal(message, thrown.Message);
    }

    // The clients as the host composes them: each ends in a handler that follows no redirect, keeps no cookie and sends no
    // trace context. The system's proxy may carry a call to Google, never one to the link-local metadata server.
    [Theory]
    [InlineData(GoogleApi.HttpClientName, true)]
    [InlineData(MetadataTokens.HttpClientName, false)]
    public async Task A_composed_client_hands_its_token_to_no_one_else(string name, bool proxy) => await With(Called, services =>
    {
        var handler = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(name);
        while (handler is DelegatingHandler outer) handler = outer.InnerHandler!;
        var primary = Assert.IsType<SocketsHttpHandler>(handler);
        Assert.Equal((false, false, proxy), (primary.AllowAutoRedirect, primary.UseCookies, primary.UseProxy));
        Assert.IsType(System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator().GetType(), primary.ActivityHeadersPropagator);
    });

    // Every level logged, an identity token, an access token and an API call asked: no line of any category names them.
    [Fact]
    public async Task Asking_google_writes_nothing_to_the_log()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var bank = new ApiHost();
        await using var host = bank.WithWebHostBuilder(b =>
        {
            Array.ForEach(Called, s => b.UseSetting(s.Key, s.Value));
            b.UseSetting("Logging:LogLevel:Default", "Trace");
            b.ConfigureTestServices(s =>
            {
                s.AddHttpClient(MetadataTokens.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => new PlatformStub(r => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(r.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal) ? """{"access_token":"SECRET","expires_in":3600}""" : TestJwt.Expiring(DateTimeOffset.UtcNow.AddHours(1))),
                }));
                s.AddHttpClient(GoogleApi.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => PlatformStub.Replying(HttpStatusCode.OK, "{}"));
                s.AddSingleton<ILoggerProvider>(log);
            });
        });

        await host.Services.GetRequiredService<IGoogleTokens>().IdentityAsync("https://AUDIENCE.test", ct);
        using var answer = await host.Services.GetRequiredService<GoogleApi>().SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "https://storage.googleapis.com/b/OBJECT"), ct);

        Assert.NotEmpty(log.Entries); // the log was heard
        string[] unnamed = ["googleapis.com", "metadata.google.internal", "AUDIENCE", "OBJECT", "SECRET"];
        Assert.All(unnamed, word => Assert.DoesNotContain(log.Entries, e => e.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    private static readonly (string Key, string Value)[] Called = [("Platform:Url", "https://platform.test"), ("Platform:Audience", "https://platform.test")];

    private static WebApplicationFactory<Program> Bank(ApiHost bank, PlatformStub metadata, PlatformStub platform, EveryLog log) => bank.WithWebHostBuilder(b =>
    {
        Array.ForEach(Called, s => b.UseSetting(s.Key, s.Value));
        b.ConfigureTestServices(s =>
        {
            s.AddHttpClient(MetadataTokens.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => metadata);
            s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform);
            s.AddSingleton<ILoggerProvider>(log);
        });
    });

    // Each kind of client says it: a page's, and the attached news' (readText).
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_platform_that_refuses_the_identity_is_unavailable_and_the_log_says_it_is_no_outage(HttpStatusCode status)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var bank = new ApiHost();
        await using var host = Bank(bank, PlatformStub.Replying(HttpStatusCode.OK, TestJwt.Expiring(DateTimeOffset.UtcNow.AddHours(1))), PlatformStub.Replying(status), log);
        using var client = host.CreateClient();
        var warning = $"Warning | Platform: it refused this host's identity with {(int)status}; check Platform:Audience and this host's right to invoke it |";

        using var page = await client.GetAsync($"/api/v1/pages/{new string('a', 64)}", ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, page.StatusCode);
        Assert.Single(log.Entries, e => e.Contains(warning, StringComparison.Ordinal));

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => host.Services.GetRequiredService<Core.PublicTextReading.INewsStageReadings>()
            .ReadAsync([new("k", ["text"], ["name"])], new DateOnly(2026, 12, 24), ct));
        Assert.Equal(2, log.Entries.Count(e => e.Contains(warning, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Without_a_token_the_platform_is_unavailable_and_the_log_says_why()
    {
        var log = new EveryLog();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, "{}");
        await using var bank = new ApiHost();
        await using var host = Bank(bank, PlatformStub.Replying(HttpStatusCode.NotFound, "SECRET"), platform, log);
        using var client = host.CreateClient();

        using var page = await client.GetAsync($"/api/v1/pages/{new string('a', 64)}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, page.StatusCode);
        Assert.Contains("PLATFORM_UNAVAILABLE", await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Empty(platform.Sent);
        Assert.Single(log.Entries, e => e.Contains("Warning | Platform: no identity token could be obtained: Google answered 404. |", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => e.Contains("SECRET", StringComparison.Ordinal) || e.Contains("sending request", StringComparison.Ordinal));
    }
}
