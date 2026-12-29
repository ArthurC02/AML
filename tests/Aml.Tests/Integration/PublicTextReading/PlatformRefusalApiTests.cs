using System.Net;
using System.Text.Json.Nodes;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(ReadUrlsRequest), typeof(GetDocumentsRequest), typeof(ReadTextRequest))]
public sealed class PlatformRefusalApiTests(PlatformRefusalApiTests.OneHost host) : IClassFixture<PlatformRefusalApiTests.OneHost>
{
    private const string NotHeld = """{"texts":[{"documentId":"none","textHash":"none"}],"names":[]}""";

    public sealed class OneHost : IAsyncDisposable
    {
        private readonly PlatformHost _platform = new();

        public OneHost() => Client = _platform.CreateClient();

        public HttpClient Client { get; }

        public ValueTask DisposeAsync()
        {
            Client.Dispose();
            return _platform.DisposeAsync();
        }
    }

    private async Task AssertAnsweredAsync(string path, string body, string? errors)
    {
        var ct = TestContext.Current.CancellationToken;

        using var answer = await host.Client.PostAsync(path, CloudRoles.Json(body), ct);

        Assert.Equal(errors is null ? HttpStatusCode.OK : HttpStatusCode.BadRequest, answer.StatusCode);
        if (errors is null) return;
        var text = await answer.Content.ReadAsStringAsync(ct);
        var problem = JsonNode.Parse(text)!;
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", errors), ((string?)problem["type"], problem["errors"]!.ToJsonString()));
        Assert.DoesNotContain("Chang", text, StringComparison.Ordinal);
    }

    private static string Repeated(string value, int count) => string.Join(',', Enumerable.Repeat(value, count));

    [Theory]
    [InlineData("/v1/documents", """{"urls":[]}""", """[{"parameter":"urls","problem":"MISSING"}]""")]
    [InlineData("/v1/documents", """{"urls":[{501}]}""", """[{"parameter":"urls","problem":"COUNT"}]""")]
    [InlineData("/v1/documents", """{"urls":["Chang"],"waitSeconds":301}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    [InlineData("/v1/documents", """{"urls":["Chang"],"waitSeconds":-1}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    [InlineData("/v1/documents/lookup", """{"documentIds":[{501}]}""", """[{"parameter":"documentIds","problem":"COUNT"}]""")]
    [InlineData("/v1/documents/lookup", """{"documentIds":["Chang"],"waitSeconds":301}""", """[{"parameter":"waitSeconds","problem":"RANGE"}]""")]
    public Task Too_many_documents_or_too_long_a_wait_is_refused_whole(string path, string body, string errors) =>
        AssertAnsweredAsync(path, body.Replace("{501}", Repeated("\"Chang\"", 501), StringComparison.Ordinal), errors);

    [Theory]
    [InlineData("{100}", null)]
    [InlineData("{101}", """[{"parameter":"items","problem":"COUNT"}]""")]
    [InlineData("""null,{"texts":[]},{"texts":[{}],"names":[" "]},{"texts":[{"text":"Chang","documentId":"a","textHash":"b"}],"names":["Chang"]}""",
        """[{"item":0,"parameter":"item","problem":"MISSING"},{"item":1,"parameter":"texts","problem":"MISSING"},{"item":1,"parameter":"names","problem":"MISSING"},"""
        + """{"item":2,"parameter":"texts","problem":"MISSING"},{"item":2,"parameter":"names","problem":"MISSING"},{"item":3,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"texts":[{"text":"{5242880}"}],"names":[]},{"texts":[{"text":"{5242880}a"}],"names":[]}""", """[{"item":1,"parameter":"texts","problem":"SIZE"}]""")]
    [InlineData("""{"texts":[{"text":"a"}],"names":[],"publishedOn":[]},{"texts":[{"text":"a"}],"names":[],"publishedOn":[{"year":1989}]},{"texts":[{"text":"a"}],"names":[],"publishedOn":[{"year":1990}]}""",
        """[{"item":0,"parameter":"publishedOn","problem":"COUNT"},{"item":1,"parameter":"publishedOn","problem":"RANGE"},{"parameter":"asOf","problem":"RANGE"}]""", "1989-12-31")]
    public Task An_item_that_cannot_be_read_refuses_the_request_and_is_named_by_its_place(string items, string? errors, string asOf = "1990-01-01")
    {
        var written = items.Replace("{100}", Repeated(NotHeld, 100), StringComparison.Ordinal).Replace("{101}", Repeated(NotHeld, 101), StringComparison.Ordinal)
            .Replace("{5242880}", new string('a', 5_242_880), StringComparison.Ordinal);
        return AssertAnsweredAsync("/v1/readings", $$"""{"items":[{{written}}],"asOf":"{{asOf}}"}""", errors);
    }
}
