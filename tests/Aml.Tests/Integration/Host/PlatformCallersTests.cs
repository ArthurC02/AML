extern alias platform;

using System.Net;
using Aml.Core.Search;
using Microsoft.Extensions.DependencyInjection;
using platform::Aml.Platform.Host;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(Callers), typeof(PlatformRole))]
public sealed class PlatformCallersTests : PlatformRoleTestBase
{
    private const string NotAllowed = "403 CALLER_NOT_ALLOWED";

    private static HttpRequestMessage Asked(string path, string body, string caller)
    {
        var request = new HttpRequestMessage(path.EndsWith("/none", StringComparison.Ordinal) ? HttpMethod.Get : HttpMethod.Post, path) { Headers = { { "Authorization", CloudRoles.TokenOf(caller) } } };
        if (request.Method == HttpMethod.Post) request.Content = CloudRoles.Json(body);
        return request;
    }

    private static async Task<string> AnsweredAsync(HttpClient client, HttpRequestMessage request)
    {
        using var asked = request;
        using var answer = await client.SendAsync(asked, Ct);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("aml-", text, StringComparison.Ordinal);
        return answer.IsSuccessStatusCode ? $"{(int)answer.StatusCode}" : $"{(int)answer.StatusCode} {((string)(await BodyAsync(answer))["type"]!).Split('/')[^1]}";
    }

    [Theory]
    [InlineData("/v1/documents")]
    [InlineData("/v1/documents/lookup")]
    [InlineData("/v1/documents/none")]
    [InlineData("/v1/readings")]
    [InlineData("/v1/searches")]
    [InlineData("/v1/lookups")]
    public async Task An_account_not_configured_and_an_operation_not_given_are_refused_before_the_body_is_read(string path)
    {
        using var search = PlatformStub.Replying(HttpStatusCode.NotFound);
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search,
            settings: CloudRoles.Caller("agent", [path == "/v1/readings" ? "getDocument" : "readText"]));
        using var client = evidence.CreateClient();

        Assert.Equal(NotAllowed, await AnsweredAsync(client, Asked(path, "no JSON", "stranger")));
        Assert.Equal(NotAllowed, await AnsweredAsync(client, Asked(path, "no JSON", "agent")));
        Assert.NotEqual(NotAllowed, await AnsweredAsync(client, Asked(path, "no JSON", "bank")));
        Assert.Empty(search.Sent);
    }

    [Theory]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/case/1"],"includeText":true}""")]
    [InlineData("/v1/documents/lookup", """{"documentIds":["none"],"includeText":true}""")]
    [InlineData("/v1/searches", """{"query":"q","count":1,"includeText":true}""")]
    public async Task The_documents_texts_are_refused_to_a_caller_without_the_right_to_them(string path, string body)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock, services: s => s.AddSingleton<IWebSearch>(new RoleWebSearch(Url)));
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler(), settings: CloudRoles.Caller("agent", CloudRoles.Operations));
        using var client = evidence.CreateClient();

        Assert.Equal(NotAllowed, await AnsweredAsync(client, Asked(path, body, "agent")));
        Assert.Empty(_cloud.Tasks);
        Assert.Equal("200", await AnsweredAsync(client, Asked(path, body.Replace("true", "false", StringComparison.Ordinal), "agent")));
        Assert.Equal("200", await AnsweredAsync(client, Asked(path, body, "bank")));
    }

    [Theory]
    [InlineData("agent", "agent")]
    [InlineData("Someone Else", null)]
    [InlineData(null, null)]
    public async Task Search_puts_the_caller_it_was_told_on_the_fetch_s_task_and_nothing_that_is_no_caller_s_name(string? told, string? caller)
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        using var client = search.Server.CreateClient();
        if (told is not null) client.DefaultRequestHeaders.Add("X-Aml-Caller", told);

        Assert.Equal("200", await AnsweredAsync(client, new(HttpMethod.Post, "/internal/documents") { Content = CloudRoles.Json($$"""{"urls":["{{Url}}"]}""") }));

        Assert.Equal(caller, CloudStandIn.OrderOf(Assert.Single(_cloud.Tasks).Value).Asker?.Caller);
    }
}
