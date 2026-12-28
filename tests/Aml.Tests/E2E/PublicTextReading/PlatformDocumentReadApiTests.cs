using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Infra.PublicTextReading.Web;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Dapper;
using Microsoft.Data.Sqlite;
using static Aml.Tests.DocumentsPlatform;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(DocumentReceiver))]
public sealed class PlatformDocumentReadApiTests
{
    private const string Canonical = "https://news.example.test/case/7";
    private static readonly string Id = DocumentId.Of(Canonical).ToString();
    private static readonly FakeStageReader Reader = new(StageReaderNames.Classifier, LegalStage.Indicted);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_url_is_fetched_by_a_job_here_and_read_as_the_one_application_reads_it_and_only_document_and_job_rows_are_kept()
    {
        var clock = new ManualTimeProvider(T0);
        await using var platform = new DocumentsPlatform(Web(Article()), clock) { Reader = Reader }.Start();
        using var client = platform.CreateClient();

        await AssertQueuedAsync(client);

        var read = await Read(client, Id, Ct);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/documents/{Id[..16]}", Ct)).StatusCode);

        await AssertReadAsTheOneApplicationAsync(client, clock, read);
        Assert.Empty(Reader.Calls);

        var readReceipt = JsonNode.Parse($$$"""{"documentId":"{{{Id}}}","url":"{{{Canonical}}}","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":{{{read["document"]!["fetchedAt"]!.ToJsonString()}}}}""")!;
        await AssertAnsweredAtOnceAsync(client, read, readReceipt);
        await using var db = new SqliteConnection(platform.ConnectionString);
        await Wait.UntilAsync(() => db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job WHERE job_type = 'FETCH_PAGE' AND status = 'SUCCEEDED'"),
            n => n == 1, "the page job to complete", Ct);
        clock.Advance(TimeSpan.FromDays(400));
        using var later = await client.PostAsync("/v1/documents", Urls(Canonical), Ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, (await Lines(later, Ct))[0]["documents"]![0]!["receipt"]));

        await AssertLookedUpAsync(client, read);
        await AssertOnlyDocumentAndJobRowsAsync(db);
    }

    private static async Task AssertQueuedAsync(HttpClient client)
    {
        using var posted = await client.PostAsync("/v1/documents", Urls("https://News.Example.test/case/7?utm_source=feed#top"), Ct);

        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        var expectedQueued = $$$"""{"schemaVersion":2,"documents":[{"receipt":{"documentId":"{{{Id}}}","url":"{{{Canonical}}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}]}""";
        var queued = await Lines(posted, Ct);
        Assert.Equal("application/x-ndjson", posted.Content.Headers.ContentType?.MediaType);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expectedQueued), queued[0]), queued[0].ToJsonString());
    }

    private static async Task AssertReadAsTheOneApplicationAsync(HttpClient client, ManualTimeProvider clock, JsonNode read)
    {
        var stored = await ReadByTheOneApplicationAsync(clock);
        Assert.Equal(DocumentStatus.Read, stored.Status);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored with { Text = null }, AmlJson.Options), read["document"]), read.ToJsonString());
        using var withText = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { Id }, includeText = true }), Ct);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(stored, AmlJson.Options), (await Lines(withText, Ct))[0]["document"]));
        Assert.Equal((2, "WEB_PAGE", $"WEB:{Id}"), ((int)read["schemaVersion"]!, (string?)read["document"]!["source"], (string?)read["document"]!["documentKey"]));
    }

    private static async Task<DocumentRecord> ReadByTheOneApplicationAsync(ManualTimeProvider clock)
    {
        using var oneApplicationDb = new TestDatabase();
        var oneApplication = new LocalDocuments(new DocumentStore(oneApplicationDb.Db),
            (u, c) => new WebPages(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), Web(Article()), clock)).FetchAsync(u, c), clock);
        await oneApplication.SubmitOneAsync(Canonical, transient: false, Ct);
        await new JobDispatcher(JobStoreExtensions.Jobs(oneApplicationDb.Db), new BatchOptions(), clock, oneApplication.Fetcher).RunOnceAsync(Ct);
        return (await oneApplication.GetAsync(DocumentId.Parse(Id), Ct))!;
    }

    private static async Task AssertAnsweredAtOnceAsync(HttpClient client, JsonNode read, JsonNode readReceipt)
    {
        using var again = await client.PostAsync("/v1/documents", Urls(Canonical), Ct);
        var againLines = await Lines(again, Ct);
        Assert.True(JsonNode.DeepEquals(readReceipt, againLines[0]["documents"]![0]!["receipt"]), againLines[0].ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""{"schemaVersion":2,"documentId":"{{Id}}","document":{{read["document"]!.ToJsonString()}}}"""), againLines[1]), againLines[1].ToJsonString());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"schemaVersion":2,"end":true,"complete":true,"pending":[]}"""), againLines[2]));
    }

    private static async Task AssertLookedUpAsync(HttpClient client, JsonNode read)
    {
        using var looked = await client.PostAsync("/v1/documents/lookup", Json(new { documentIds = new[] { new string('0', 64), Id, "QZMARK7" } }), Ct);
        var lines = await Lines(looked, Ct);
        Assert.Equal((HttpStatusCode.OK, "application/x-ndjson"), (looked.StatusCode, looked.Content.Headers.ContentType?.MediaType));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            [{"schemaVersion":2,"documentId":"QZMARK7","document":null},
             {"schemaVersion":2,"documentId":"{{new string('0', 64)}}","document":null},
             {"schemaVersion":2,"documentId":"{{Id}}","document":{{read["document"]!.ToJsonString()}}},
             {"schemaVersion":2,"end":true,"complete":true,"pending":[]}]
            """), new JsonArray([.. lines])), string.Join('\n', lines.Select(l => l.ToJsonString())));
    }

    private static async Task AssertOnlyDocumentAndJobRowsAsync(SqliteConnection db)
    {
        var tables = await db.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'");
        var written = new List<string>();
        foreach (var table in tables)
            if (await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM \"{table}\"") > 0) written.Add(table);
        Assert.Equal(["document", "job", "schemaversions"], written.Select(t => t.ToLowerInvariant()).Order(StringComparer.Ordinal));
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM job"));
        SqliteConnection.ClearPool(db);
    }
}
