using System.Net;
using System.Text.Json.Nodes;
using Aml.Core.Search;
using Aml.Infra.Search.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Integration.Search;

[Integration(typeof(SearchWebRequest), typeof(PlatformSearch))]
public sealed class PlatformSearchRefusalApiTests(PlatformSearchRefusalApiTests.TwoServices services) : IClassFixture<PlatformSearchRefusalApiTests.TwoServices>
{
    public sealed class TwoServices : IWebSearch, IAsyncDisposable
    {
        private readonly CloudStandIn _cloud = new(TimeProvider.System);
        private readonly PlatformHost _search, _evidence;

        public TwoServices()
        {
            _search = CloudRoles.Host("search", _cloud, TimeProvider.System, services: s => s.AddSingleton<IWebSearch>(this));
            _evidence = CloudRoles.Host("evidence-api", _cloud, TimeProvider.System, _search.Server.CreateHandler());
            Client = _evidence.CreateClient();
        }

        public HttpClient Client { get; }

        public Exception? Failure { get; set; }

        public string Provider => "fake";

        public Task<WebSearchAnswer> SearchAsync(string query, int count, CancellationToken ct) =>
            Failure is { } failure ? Task.FromException<WebSearchAnswer>(failure) : Task.FromResult(new WebSearchAnswer([]));

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _evidence.DisposeAsync();
            await _search.DisposeAsync();
            _cloud.Dispose();
        }
    }

    private async Task<HttpResponseMessage> AskAsync(string body, Exception? failure = null)
    {
        services.Failure = failure;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/searches") { Content = CloudRoles.Json(body), Headers = { { "Accept", "application/json, application/x-ndjson" } } };
        return await services.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonNode> ProblemAsync(HttpResponseMessage answer)
    {
        var text = await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Chang", text, StringComparison.Ordinal);
        return JsonNode.Parse(text)!;
    }

    [Theory]
    [InlineData("quota for 30 s", HttpStatusCode.TooManyRequests, "SEARCH_QUOTA_SPENT", "30")]
    [InlineData("quota", HttpStatusCode.TooManyRequests, "SEARCH_QUOTA_SPENT", null)]
    [InlineData("away", HttpStatusCode.ServiceUnavailable, "SEARCH_UNAVAILABLE", null)]
    [InlineData("query refused", HttpStatusCode.UnprocessableEntity, "SEARCH_REJECTED", null)]
    [InlineData("host refused", HttpStatusCode.FailedDependency, "SEARCH_PROVIDER_FAULT", null)]
    public async Task A_provider_s_refusal_keeps_its_status_through_evidence_api(string failure, HttpStatusCode status, string code, string? retryAfter)
    {
        using var answer = await AskAsync("""{"query":"Chang Wen-hua","count":10}""", failure switch
        {
            "quota for 30 s" => new WebSearchQuotaSpentException("spent", TimeSpan.FromSeconds(30)),
            "quota" => new WebSearchQuotaSpentException("spent", null),
            "away" => new WebSearchUnavailableException("away"),
            "query refused" => new WebSearchRejectedException("refused"),
            _ => new WebSearchProviderFaultException("refused"),
        });

        var problem = await ProblemAsync(answer);
        Assert.Equal((status, $"/api/v1/codes/{code}", $$"""[{"problem":"{{code}}"}]"""), (answer.StatusCode, (string?)problem["type"], problem["errors"]!.ToJsonString()));
        Assert.Equal(retryAfter, answer.Headers.RetryAfter?.ToString());
    }

    [Theory]
    [InlineData("{}", """[{"parameter":"query","problem":"MISSING"},{"parameter":"count","problem":"MISSING"}]""")]
    [InlineData("""{"query":" ","count":0}""", """[{"parameter":"query","problem":"MISSING"},{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":"{495}Chang!","count":11}""", """[{"parameter":"query","problem":"SIZE"},{"parameter":"count","problem":"RANGE"}]""")]
    [InlineData("""{"query":"{495}Chang","count":10}""", null)]
    [InlineData("""{"query":"Chang","count":1,"waitSeconds":301}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    public async Task A_query_that_cannot_be_searched_names_the_parameter_only(string body, string? errors)
    {
        using var answer = await AskAsync(body.Replace("{495}", new string('a', 495), StringComparison.Ordinal));

        Assert.Equal(errors is null ? (HttpStatusCode.OK, "application/x-ndjson") : (HttpStatusCode.BadRequest, "application/problem+json"),
            (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
        if (errors is not null) Assert.Equal(errors, (await ProblemAsync(answer))["errors"]!.ToJsonString());
    }
}
