using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Tests.DocumentsPlatform;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
public sealed class PlatformDocumentsApiTests
{
    [Fact]
    public async Task A_url_that_cannot_be_fetched_is_an_entry_naming_the_rule()
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = new DocumentsPlatform(web, new ManualTimeProvider(T0)).Start();
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync("/v1/documents", new StringContent("""{"urls":["https://user:secret@news.example.test/a",null]}""", Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var lines = await Lines(answer, ct);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"schemaVersion":2,"documents":[{"rule":"a user name or password in the URL"},{"rule":"no URL"}]},{"schemaVersion":2,"end":true,"complete":true,"pending":[]}]"""),
            new JsonArray([.. lines])), string.Join('\n', lines.Select(l => l.ToJsonString())));
        Assert.Empty(web.Requested);
    }

    [Theory]
    [InlineData("/v1/documents", "null", "urls", "MISSING")]
    [InlineData("/v1/documents", """{"urls":[]}""", "urls", "MISSING")]
    [InlineData("/v1/documents", "501", "urls", "COUNT")]
    [InlineData("/v1/documents", """{"urls":""", "body", "MALFORMED")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/1"],"transient":true}""", "body", "UNKNOWN_FIELD")]
    [InlineData("/v1/documents", """{"urls":["https://news.example.test/1"],"waitSeconds":301}""", "waitSeconds", "RANGE")]
    [InlineData("/v1/documents/lookup", """{"documentIds":[]}""", "documentIds", "MISSING")]
    [InlineData("/v1/documents/lookup", "501", "documentIds", "COUNT")]
    [InlineData("/v1/documents/lookup", """{"documentIds":["a"],"waitSeconds":-1}""", "waitSeconds", "RANGE")]
    public async Task A_request_without_its_list_or_over_its_cap_is_refused_whole(string path, string body, string parameter, string problem)
    {
        var ct = TestContext.Current.CancellationToken;
        var web = Web(Article());
        await using var platform = new DocumentsPlatform(web, new ManualTimeProvider(T0)).Start();
        using var client = platform.CreateClient();
        if (int.TryParse(body, System.Globalization.CultureInfo.InvariantCulture, out var count))
            body = JsonSerializer.Serialize(new Dictionary<string, string[]> { [parameter] = [.. Enumerable.Range(1, count).Select(i => $"https://news.example.test/{i}")] });

        using var answer = await client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"), ct);

        var refusal = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal((HttpStatusCode.BadRequest, "/api/v1/codes/INVALID_REQUEST", parameter, problem),
            (answer.StatusCode, (string?)refusal["type"], (string?)refusal["errors"]![0]!["parameter"], (string?)refusal["errors"]![0]!["problem"]));
        await using var db = new SqliteConnection(platform.ConnectionString);
        Assert.Equal((0, 0L), (web.Requested.Count, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job")));
        SqliteConnection.ClearPool(db);
    }

    [Fact]
    public async Task A_store_failure_mid_stream_ends_the_answer_without_its_last_line()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = await SlowPagePlatform.StartAsync(ct);
        using var answer = await platform.LookupAsync(30, ct);
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
        Assert.Equal(SlowPagePlatform.FastId, (string?)(await platform.NextLineAsync(reader, ct))!["documentId"]);
        var reads = platform.Store.Reads;
        platform.Store.Fail = true;

        var rest = new List<JsonNode>();
        try
        {
            while (await platform.NextLineAsync(reader, ct) is { } line) rest.Add(line);
        }
        catch (Exception e) when (e is IOException or HttpRequestException)
        {
        }

        Assert.True(platform.Store.Reads > reads);
        Assert.All(rest, l => Assert.Null(l["end"]));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("QZMARK7-chang-wen-hua")]
    public async Task A_document_id_of_another_shape_or_no_document_is_404_with_the_route_template_only(string documentId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new DocumentsPlatform(Web(Article()), new ManualTimeProvider(T0)).Start();
        using var client = platform.CreateClient();

        using var answer = await client.GetAsync($"/v1/documents/{documentId}", ct);

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/NOT_FOUND", "GET", "/v1/documents/{documentId}"),
            ((string?)problem["type"], (string?)problem["errors"]![0]!["method"], (string?)problem["errors"]![0]!["route"]));
        Assert.DoesNotContain(documentId, problem.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_of_a_url_or_a_page_is_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = new DocumentsPlatform(Web(Article("QZTEXT9")), new ManualTimeProvider(T0))
        { Reader = new FakeStageReader(StageReaderNames.LanguageModel, stage: null), LogLevel = "Trace", Log = log, Settings = [("Batch:MaxAttempts", "1")] }.Start();
        using var client = platform.CreateClient();

        using var posted = await client.PostAsync("/v1/documents", Urls("https://news.example.test/QZPATH9/story?id=QZQUERY9"), ct);
        var documentId = (string)(await Lines(posted, ct))[0]["documents"]![0]!["receipt"]!["documentId"]!;
        var read = await Read(client, documentId, ct);
        using var refused = await client.PostAsync("/v1/documents", Urls("https://QZHOST9.example.test:8443/QZPATH9"), ct);

        Assert.Equal(("READ", "a port other than 80 or 443"), ((string?)read["document"]!["status"], (string?)(await Lines(refused, ct))[0]["documents"]![0]!["rule"]));
        Assert.Contains(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
        string[] markers = ["QZPATH9", "QZQUERY9", "QZTEXT9", "張文華", "李小華"];
        Assert.DoesNotContain(log.Entries, e => markers.Any(m => e.Contains(m, StringComparison.Ordinal)));
        var refusal = await refused.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(markers.Append("QZHOST9"), m => refusal.Contains(m, StringComparison.Ordinal));
    }
}
