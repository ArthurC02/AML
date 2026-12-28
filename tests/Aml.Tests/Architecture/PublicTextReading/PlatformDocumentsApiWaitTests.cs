using System.Net;
using System.Text.Json.Nodes;
using Aml.Services.PublicTextReading.Documents;
using static Aml.Tests.DocumentsPlatform;
using static Aml.Tests.SlowPagePlatform;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentReceiver))]
public sealed class PlatformDocumentsApiWaitTests
{
    [Theory]
    [InlineData(1, null)]
    [InlineData(500, 0)]
    [InlineData(1, 300)]
    public async Task GetDocuments_takes_up_to_500_ids_and_a_wait_up_to_300_seconds(int count, int? waitSeconds)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = new DocumentsPlatform(Web(Article()), new ManualTimeProvider(T0)).Start();
        using var client = platform.CreateClient();
        string[] ids = [.. Enumerable.Range(1, count).Select(i => i.ToString("x64", System.Globalization.CultureInfo.InvariantCulture))];

        using var answer = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = ids, waitSeconds }), ct);

        var lines = await Lines(answer, ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(ids, lines.SkipLast(1).Select(l => (string)l["documentId"]!));
        Assert.All(lines.SkipLast(1), l => Assert.Null(l["document"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[^1]));
    }

    [Fact]
    public async Task A_caller_gone_mid_stream_leaves_every_fetch_to_finish_and_asking_again_answers_all_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = await SlowPagePlatform.StartAsync(ct);
        using (var answer = await platform.LookupAsync(300, ct))
        {
            using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
            Assert.Equal(FastId, (string?)(await platform.NextLineAsync(reader, ct))!["documentId"]);
            var reads = platform.Store.Reads;
            while (await platform.StepAsync(() => platform.Store.Reads > reads, ct)) { }
            Assert.False(platform.Store.LastRead.IsCancellationRequested);
        }
        await Wait.UntilAsync(() => Task.FromResult(platform.Store.LastRead.IsCancellationRequested), cancelled => cancelled, "the reading to be cancelled", ct);
        platform.LetTheSlowPageCome();
        await Read(platform.Client, SlowId, ct);

        using var again = await platform.Client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { FastId, SlowId } }), ct);
        var lines = await Lines(again, ct);
        Assert.Equal([(FastId, "READ"), (SlowId, "READ")], lines.SkipLast(1).Select(l => ((string)l["documentId"]!, (string)l["document"]!["status"]!)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[^1]));
    }

    [Fact]
    public async Task The_wait_passing_ends_the_answer_with_the_document_still_fetching_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = await SlowPagePlatform.StartAsync(ct);
        var asked = platform.Clock.GetUtcNow();
        using var answer = await platform.LookupAsync(30, ct);
        Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));

        var lines = await platform.LinesToTheEndAsync(reader, ct);

        Assert.Equal(FastId, (string?)lines[0]["documentId"]);
        var heartbeats = lines.Skip(1).SkipLast(1).ToList();
        Assert.NotEmpty(heartbeats);
        Assert.All(heartbeats, h => Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"waiting":["{{SlowId}}"]}"""), h)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"end":true,"complete":false,"pending":["{{SlowId}}"]}"""), lines[^1]));
        Assert.True(platform.Clock.GetUtcNow() - asked >= TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_document_that_settles_during_the_wait_comes_in_the_same_answer()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = await SlowPagePlatform.StartAsync(ct);
        var asked = platform.Clock.GetUtcNow();
        using var answer = await platform.LookupAsync(30, ct);
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
        Assert.Equal(FastId, (string?)(await platform.NextLineAsync(reader, ct))!["documentId"]);
        platform.LetTheSlowPageCome();
        await Read(platform.Client, SlowId, ct);

        var lines = (await platform.LinesToTheEndAsync(reader, ct)).Where(l => l["waiting"] is null).ToList();

        Assert.Equal((SlowId, "READ"), ((string)lines[0]["documentId"]!, (string)lines[0]["document"]!["status"]!));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), lines[1]));
        Assert.True(platform.Clock.GetUtcNow() - asked < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task ReadUrls_names_every_document_first_and_a_caller_cut_off_goes_on_by_the_document_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var platform = await SlowPagePlatform.StartAsync(ct);
        var ids = await CutOffAfterTheFastPageAsync(platform, ct);
        platform.LetTheSlowPageCome();
        await Read(platform.Client, SlowId, ct);

        using var resumed = await platform.Client.PostAsync("/v1/documents/lookup", Json(new { documentIds = ids, waitSeconds = 300 }), ct);

        Assert.Equal([(SlowId, "READ"), (FastId, "READ")], (await Lines(resumed, ct)).SkipLast(1).Select(l => ((string)l["documentId"]!, (string)l["document"]!["status"]!)));
    }

    private static async Task<string[]> CutOffAfterTheFastPageAsync(SlowPagePlatform platform, CancellationToken ct)
    {
        using var answer = await platform.ReadUrlsAsync(ct);
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));
        var documents = (await platform.NextLineAsync(reader, ct))!["documents"]!.AsArray().Select(p => p!["receipt"]!).ToList();
        Assert.Equal([(SlowId, "PENDING"), (FastId, "READ")], documents.Select(p => ((string)p["documentId"]!, (string)p["status"]!)));
        var fast = (await platform.NextLineAsync(reader, ct))!;
        Assert.Equal(FastId, (string?)fast["documentId"]);
        Assert.Contains("被告張文華（男，45歲）涉嫌詐欺", (string?)fast["document"]!["text"], StringComparison.Ordinal);
        return [.. documents.Select(p => (string)p["documentId"]!)];
    }

    [Theory]
    [InlineData("/v1/documents")]
    [InlineData("/v1/readings")]
    public async Task A_body_over_the_limit_is_a_413_problem_and_no_server_error_is_logged(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var platform = new DocumentsPlatform(Web(Article()), new ManualTimeProvider(T0))
        { LogLevel = "Information", Log = log, Settings = [("Api:MaxRequestBytes", "1024"), ("urls", "http://127.0.0.1:0")] }.Start();
        platform.UseKestrel();
        platform.StartServer();
        using var client = platform.CreateClient();

        using var answer = await client.PostAsync(path, Urls("https://news.example.test/" + new string('a', 2048)), ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/HTTP_ERROR", "The body is over 1024 bytes.", "body", "SIZE"),
            ((string?)problem["type"], (string?)problem["detail"], (string?)problem["errors"]![0]!["parameter"], (string?)problem["errors"]![0]!["problem"]));
        Assert.DoesNotContain(path, problem.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(log.Entries, e => e.StartsWith("Error", StringComparison.Ordinal) || e.StartsWith("Critical", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Entries, e => e.Contains("BadHttpRequestException", StringComparison.Ordinal));
    }
}
