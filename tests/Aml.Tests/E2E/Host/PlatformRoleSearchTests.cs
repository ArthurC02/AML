extern alias platform;

using System.Net;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Microsoft.Extensions.DependencyInjection;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.E2E.Host;

[EndToEnd(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRoleSearchTests : PlatformRoleTestBase
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";

    private static HttpRequestMessage AskedWithHeadersOfTheBank() => new(HttpMethod.Post, "/v1/searches")
    {
        Content = CloudRoles.Json(Query.Replace("}", ",\"waitSeconds\":0,\"includeText\":true}", StringComparison.Ordinal)),
        Headers =
        {
            { "Authorization", CloudRoles.TokenOf("bank") }, { "X-Aml-Caller", "agent" }, { "X-Request-Id", RequestId }, { "Cookie", "a=b" }, { "X-Case", "CASE-1" },
            { "traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01" },
        },
    };

    [Fact]
    public async Task Search_is_asked_with_the_query_and_the_count_and_no_other_header_but_the_request_id_and_the_name_of_the_token_s_caller()
    {
        var provider = new RoleWebSearch(Url);
        await using var search = CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(provider));
        using var arrivals = new Arrivals(search.Server.CreateHandler());
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, arrivals);
        using var bank = evidence.CreateClient();
        using var request = AskedWithHeadersOfTheBank();

        using var answer = await bank.SendAsync(request, Ct);

        Assert.Equal([$"POST {CloudRoles.SearchUrl}/internal/searches Accept=application/json; Authorization=Bearer identity-for-{CloudRoles.SearchUrl}; X-Request-ID={RequestId}; X-Aml-Caller=bank; "
            + "Content-Type=application/json; charset=utf-8"], arrivals.Seen);
        Assert.Equal(["\"司徒標記\" (詐欺 OR 洗錢)"], provider.Asked);
        Assert.Equal("application/x-ndjson", answer.Content.Headers.ContentType?.MediaType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            {"results":[{"rank":1,"outcome":"ALLOWED","url":"{{Url}}","title":"標題","documentId":"{{Id}}"}],"allowedHosts":["news.example.test"]}
            """), await HeadAsync(answer)));
    }

    [Fact]
    public async Task The_client_of_search_follows_no_redirect_and_adds_no_cookie_trace_or_log()
    {
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock);
        var chain = new List<HttpMessageHandler>();
        for (HttpMessageHandler? h = evidence.Services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(SearchClients.HttpClientName); h is not null; h = (h as DelegatingHandler)?.InnerHandler)
            chain.Add(h);

        Assert.DoesNotContain(chain, h => h.GetType().Name.Contains("Logging", StringComparison.Ordinal));
        var primary = Assert.IsType<SocketsHttpHandler>(chain[^1]);
        Assert.Equal((false, false), (primary.AllowAutoRedirect, primary.UseCookies));
        Assert.IsType(System.Diagnostics.DistributedContextPropagator.CreateNoOutputPropagator().GetType(), primary.ActivityHeadersPropagator);
    }

    [Fact]
    public async Task The_seconds_a_spent_quota_asks_for_come_through()
    {
        using var search = new PlatformStub(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = CloudRoles.Json("""{"type":"/api/v1/codes/SEARCH_QUOTA_SPENT"}"""),
            Headers = { RetryAfter = new(TimeSpan.FromMinutes(30)) },
        });
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search);
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        Assert.Equal((429, "/api/v1/codes/SEARCH_QUOTA_SPENT", "1800"), ((int)answer.StatusCode, (string?)(await BodyAsync(answer))["type"], answer.Headers.RetryAfter?.ToString()));
    }

    [Theory]
    [InlineData(422, "application/problem+json", "SEARCH_REJECTED", null)]
    [InlineData(424, "application/problem+json", "SEARCH_PROVIDER_FAULT", null)]
    [InlineData(503, "application/problem+json", "SEARCH_UNAVAILABLE", null)]
    [InlineData(503, "application/problem+json", "PLATFORM_UNAVAILABLE", "The platform answered 503.")]
    [InlineData(500, "application/problem+json", "INTERNAL", "The platform answered 500.")]
    [InlineData(200, "text/html", "", "Something other than the platform answered: the answer is not application/json.")]
    [InlineData(302, "text/html", "", "The platform refused the request with 302.")]
    [InlineData(400, "application/problem+json", "INVALID_REQUEST", "The platform refused the request with 400.")]
    [InlineData(401, "text/html", "", "The platform refused this host's identity with 401.")]
    [InlineData(403, "text/html", "", "The platform refused this host's identity with 403.")]
    [InlineData(429, "text/html", "", "The platform answered 429.")]
    public async Task Search_s_refusal_keeps_its_status_and_any_other_answer_is_the_platform_unavailable(int status, string type, string code, string? unavailable)
    {
        using var search = PlatformStub.Replying((HttpStatusCode)status, $$"""{"type":"/api/v1/codes/{{code}}","detail":"司徒標記"}""", type);
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log);
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        Assert.Equal(Query, Assert.Single(search.Sent).Body);
        if (unavailable is null) Assert.Equal((status, $"/api/v1/codes/{code}"), ((int)answer.StatusCode, (string?)(await BodyAsync(answer))["type"]));
        else await UnavailableAsync(answer, log, unavailable);
        Assert.DoesNotContain("司徒標記", await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.Contains("司徒標記", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, "The platform could not be reached (ConnectionError).")]
    [InlineData(false, "No identity token for the platform could be obtained.")]
    public async Task Without_an_answer_or_a_token_the_platform_is_unavailable(bool token, string reason)
    {
        using var search = new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log, services: s =>
        {
            if (!token) s.AddSingleton<Infra.GoogleCloud.IGoogleTokens>(new NoToken());
        });
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        await UnavailableAsync(answer, log, reason);
        Assert.Equal(token ? 1 : 0, search.Sent.Count);
    }

    private sealed class NoToken : Infra.GoogleCloud.IGoogleTokens
    {
        public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult("access");

        public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new Infra.GoogleCloud.GoogleApiException(null, "Google could not be reached.");
    }

    private static async Task UnavailableAsync(HttpResponseMessage answer, EveryLog log, string reason)
    {
        var problem = await BodyAsync(answer);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "/api/v1/codes/PLATFORM_UNAVAILABLE", "公開資料平台無法使用", "PLATFORM_UNAVAILABLE"),
            (answer.StatusCode, (string?)problem["type"], (string?)problem["title"], (string?)problem["errors"]![0]!["problem"]));
        Assert.Single(log.Entries, e => e.StartsWith($"Warning | Platform searchWeb: search gave no answer of its own ({reason})", StringComparison.Ordinal));
    }
}
