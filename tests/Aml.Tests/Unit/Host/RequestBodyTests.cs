extern alias platform;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using platform::Aml.Platform.Host;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(RequestBody))]
public class RequestBodyTests
{
    private const string Fix = "Send the fields.";

    private static async Task<(T? Request, ProblemHttpResult? Refused)> Read<T>(string body, string type = "application/json") where T : class
    {
        var http = new DefaultHttpContext().Request;
        (http.ContentType, http.Body) = (type, new MemoryStream(Encoding.UTF8.GetBytes(body)));
        return await RequestBody.ReadAsync<T>(http, Fix, TestContext.Current.CancellationToken);
    }

    private static void AssertRefused(ProblemHttpResult? refused, int status, string problem, string detail)
    {
        Assert.Equal((status, detail, Fix), (refused!.StatusCode, refused.ProblemDetails.Detail, (string?)refused.ProblemDetails.Extensions["fix"]));
        Assert.Equal($$"""[{"parameter":"body","problem":"{{problem}}"}]""", System.Text.Json.JsonSerializer.Serialize(refused.ProblemDetails.Extensions["errors"]));
    }

    [Theory]
    [InlineData("""{"urls":["https://news.example.test/1"],"waitSeconds":30,"includeText":true}""", null)]
    [InlineData("""{"urls":["https://news.example.test/1"],"張文華":true}""", "UNKNOWN_FIELD")]
    [InlineData("""{"urls":["https://news.example.test/1"],"IncludeText":true}""", "UNKNOWN_FIELD")]
    [InlineData("""{"urls":["https://news.example.test/1"],"includeText":"張文華"}""", "MALFORMED")]
    [InlineData("""{"urls":["https://news.example.test/1"],"includeText":true,"includeText":false}""", "MALFORMED")]
    [InlineData("""{"urls":""", "MALFORMED")]
    [InlineData("", "MALFORMED")]
    public async Task A_field_the_request_does_not_have_is_refused_and_told_from_a_body_that_does_not_parse(string body, string? problem)
    {
        var (request, refused) = await Read<ReadUrlsRequest>(body);

        if (problem is null)
        {
            Assert.Equal((1, null), (request!.Urls!.Count, refused));
            return;
        }
        Assert.Null(request);
        AssertRefused(refused, 400, problem, problem == "MALFORMED" ? "The body is not readable JSON." : "The body has a field this operation does not take; a field's name is matched by case.");
    }

    [Theory]
    [InlineData("""{"items":[{"texts":[{"text":"a"},{"documentId":"b","textHash":"c"}],"names":[],"publishedOn":[{"year":2026,"month":5,"day":1}],"digestOnly":true}],"asOf":"2026-12-01"}""", null)]
    [InlineData("""{"items":[{"texts":[{"text":"a"}],"names":[],"digestonly":true}]}""", "UNKNOWN_FIELD")]
    [InlineData("""{"items":[{"texts":[{"text":"a","url":"b"}],"names":[]}]}""", "UNKNOWN_FIELD")]
    [InlineData("""{"items":[{"texts":["a"],"names":[]}]}""", "MALFORMED")]
    [InlineData("""{"items":[{"texts":[{"text":"a"}],"names":[],"publishedOn":[{"year":2026,"Month":5}]}]}""", "UNKNOWN_FIELD")]
    [InlineData("""{"items":[{"texts":[{"text":"a"}],"names":[],"publishedOn":[{"year":2026,"month":13}]}]}""", "MALFORMED")]
    public async Task A_field_of_an_item_or_a_date_is_matched_too(string body, string? problem)
    {
        var (request, refused) = await Read<ReadTextRequest>(body);

        Assert.Equal(problem is null, request is not null);
        Assert.Equal(problem, refused is null ? null : (string?)JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(refused.ProblemDetails.Extensions["errors"]))![0]!["problem"]);
    }

    [Fact]
    public async Task A_body_of_another_media_type_is_not_read()
    {
        var (request, refused) = await Read<ReadUrlsRequest>("""{"urls":[]}""", "text/plain");

        Assert.Null(request);
        Assert.Equal((415, "The body is not JSON."), (refused!.StatusCode, refused.ProblemDetails.Detail));
    }
}
