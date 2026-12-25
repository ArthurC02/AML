using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Hosting.Host;
using Microsoft.AspNetCore.Hosting;

namespace Aml.Tests.E2E.Host;

/// <summary>A request field its operation does not have is refused, never passed over (pipeline-api-and-batch.md#unknown-fields).</summary>
[EndToEnd(typeof(HostSetup))]
public sealed class RequestFieldsApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private const string Item = """{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x"}}""";
    private const string CaseFields = "subjectRef, triggerEventId, files, pageIds, searchList, pageUrls";
    private const string Body = """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""";

    private static async Task AssertRefusedAsync(HttpClient client, string path, HttpContent content, string errors, string fields)
    {
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsync(path, content, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal((HttpStatusCode.BadRequest, "application/problem+json", "/api/v1/codes/INVALID_REQUEST"),
            (response.StatusCode, response.Content.Headers.ContentType?.MediaType, (string?)problem["type"]));
        Assert.Equal(errors, problem["errors"]!.ToJsonString());
        Assert.Equal(("The request has a field the operation does not take.", $"Send only the fields the operation takes: {fields}."),
            ((string?)problem["detail"], (string?)problem["fix"]));
        Assert.DoesNotContain("Zhang", text, StringComparison.OrdinalIgnoreCase); // the name sent is the caller's text
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Theory]
    [InlineData("/api/v1/cases", """{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x"},"zhangPageId":["p"]}""", Body, CaseFields)]
    [InlineData("/api/v1/batches", $$"""[{{Item}},{"subjectRef":"s","triggerEventId":"u","files":{"a.txt":"x"},"zhangPageUrl":["u"]}]""",
        """[{"item":1,"error":{"parameter":"body","problem":"UNKNOWN_FIELD"}}]""", CaseFields)]
    [InlineData("/api/v1/pages", """{"urls":[],"zhangUrl":"u"}""", Body, "urls")]
    [InlineData("/api/v1/cases/search", """{"subjectRef":"s","zhang":1}""", Body, "subjectRef, triggerEventId, pageSize, pageToken")]
    [InlineData("/api/v1/profiles/search", """{"name":"Chang Wen-hua","zhang":{"name":"x"}}""", Body, "name, top")]
    public async Task A_json_property_the_type_does_not_have_is_refused(string path, string body, string errors, string fields)
    {
        using var client = api.CreateClient();
        await AssertRefusedAsync(client, path, Json(body), errors, fields);
    }

    // Outside Development the framework answers a body it cannot bind without its reason, unless told to throw.
    [Fact]
    public async Task It_is_refused_in_production_too()
    {
        await using var host = api.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        using var client = host.CreateClient();
        await AssertRefusedAsync(client, "/api/v1/cases/search", Json("""{"zhang":1}"""), Body, "subjectRef, triggerEventId, pageSize, pageToken");
    }

    [Theory]
    [InlineData("/api/v1/cases", "zhangPageId", false, CaseFields)]
    [InlineData("/api/v1/cases/unknown/analyses", "pageUrls", false, "files, pageIds, searchList")] // a re-analysis takes no URLs
    [InlineData("/api/v1/profiles/import", "zhang", false, "files")]
    [InlineData("/api/v1/profiles/import", "zhang", true, "files")] // a file part under another name
    public async Task A_form_field_the_operation_does_not_have_is_refused(string path, string name, bool file, string fields)
    {
        using var client = api.CreateClient();
        using var form = new MultipartFormDataContent { { new StringContent("x"), "files", "a.txt" } };
        if (file) form.Add(new StringContent("x"), name, "b.txt");
        else form.Add(new StringContent("x"), name);
        await AssertRefusedAsync(client, path, form, Body, fields);
    }

    // A body wrong in another way keeps the framework's problem.
    [Theory]
    [InlineData("[{")]
    [InlineData("""[{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x"},"pageIds":["p"],"pageids":[]}]""")] // a field twice, in any letter case
    [InlineData("""[{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x","a.txt":"y"}}]""")]
    public async Task A_body_that_is_not_readable_json_is_not_an_unknown_field(string body)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = api.CreateClient();
        using var response = await client.PostAsync("/api/v1/batches", Json(body), ct);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.BadRequest, """[{"method":"POST","path":"/api/v1/batches"}]"""), (response.StatusCode, problem["errors"]!.ToJsonString()));
    }
}
