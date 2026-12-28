extern alias platform;

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(NewsStageReading))]
public sealed class ReadingsApiTests
{
    private static FakeStageReader Model(string name) =>
        new(name, text => new StageAnswer(text.Contains("起訴", StringComparison.Ordinal) ? LegalStage.Indicted : LegalStage.Convicted));

    private static readonly (string[] Texts, string[] Names)[] Items =
    [
        (["檢方今日起訴張文華，指其涉嫌詐欺。"], ["張文華"]),
        (["張文華詐欺案，法院判決有罪確定。", "張文華另案仍在審理。"], ["張文華", "Chang Wen-hua"]),
    ];

    private static void AssertDigests(IEnumerable<IEnumerable<NewsDigestReading>> expected, JsonNode[] lines) =>
        Assert.Equal(expected.Select(d => JsonSerializer.Serialize(d, AmlJson.Options)), lines.Select(line => JsonSerializer.Serialize(line["digests"], AmlJson.Options)));

    [Fact]
    public async Task Each_item_is_read_as_the_stage_reading_reads_it_with_the_same_readers()
    {
        IStageReader[] readers = [Model(StageReaderNames.Classifier), Model(StageReaderNames.LanguageModel)];
        await using var host = new PlatformHost(s => Array.ForEach(readers, r => s.AddSingleton(r)));
        using var client = host.CreateClient();

        var lines = await ReadTextAsync(client, Body(Items), TestContext.Current.CancellationToken);

        var expected = JsonSerializer.SerializeToNode(Items.Select(i => NewsStageReading.Read(i.Texts, i.Names, readers)), AmlJson.Options);
        Assert.True(JsonNode.DeepEquals(expected, new JsonArray([.. lines.Select(line => line["reading"]!.DeepClone())])), lines[0].ToJsonString());
        Assert.Equal(["INDICTED", "CONVICTED"], lines.Select(line => (string?)line["reading"]!["stage"]));
        AssertDigests(Items.Select(i => i.Texts.Select(t => NewsDigests.ReadDigest(new(t), i.Names))), lines);
    }

    private static FakeNewsModel NewsModel() =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", 0.9f));

    [Fact]
    public async Task Each_text_s_digest_is_read_with_the_platform_s_news_model_and_dates_and_a_digest_only_item_asks_no_stage_model()
    {
        var (stage, model) = (new FakeStageReader(StageReaderNames.Classifier, stage: null), NewsModel());
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(stage).AddSingleton<INewsModel>(model));
        using var client = host.CreateClient();
        const string body = """{"items":[{"texts":[{"text":"檢方5月20日起訴張文華。"},{"text":"張文華去年遭搜索。"}],"names":["張文華"],"publishedOn":[{"year":2026,"month":5,"day":21},null]},"""
            + """{"texts":[{"text":"法院判處張文華有期徒刑一年。"}],"names":["張文華"],"digestOnly":true}],"asOf":"2026-12-05"}""";

        var read = await ReadTextAsync(client, new StringContent(body, Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        var asOf = new DateOnly(2026, 12, 5);
        AssertDigests(
        [
            [NewsDigests.ReadDigest(new("檢方5月20日起訴張文華。", new PartialDate(2026, 5, 21), asOf), ["張文華"], model), NewsDigests.ReadDigest(new("張文華去年遭搜索。", null, asOf), ["張文華"], model)],
            [NewsDigests.ReadDigest(new("法院判處張文華有期徒刑一年。", null, asOf), ["張文華"], model)],
        ], read);
        Assert.Equal(("ner:test ev:test", 2026, 5), ((string?)read[0]["digests"]![0]!["model"]!["version"], (int)read[0]["digests"]![0]!["events"]![0]!["dateValue"]!["year"]!,
            (int)read[0]["digests"]![0]!["events"]![0]!["dateValue"]!["month"]!));
        Assert.Null(read[1]["reading"]);
        Assert.Equal(["檢方5月20日起訴張文華。", "張文華去年遭搜索。"], stage.Calls.Select(c => c.Text));
    }

    [Fact]
    public async Task A_page_held_here_is_read_as_its_text_is_and_one_not_held_or_of_another_text_is_named_as_such()
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "https://news.example.test/case/7";
        var id = DocumentId.Of(url).ToString();
        await using var host = new DocumentsPlatform(DocumentsPlatform.Web(DocumentsPlatform.Article()), new ManualTimeProvider(T0)).Start();
        using var client = host.CreateClient();
        using (await client.PostAsync("/v1/documents", DocumentsPlatform.Urls(url), ct)) { }
        await DocumentsPlatform.Read(client, id, ct);
        using var held = await client.PostAsync("/v1/documents/lookup", DocumentsPlatform.Json(new { documentIds = new[] { id }, includeText = true }), ct);
        var text = Aml.Core.SharedKernel.TextCleaning.TextFolding.ForReading((string)(await DocumentsPlatform.Lines(held, ct))[0]["document"]!["text"]!);
        var textHash = DocumentRecord.TextHash(text);

        var lines = await ReadTextAsync(client, DocumentsPlatform.Json(new
        {
            items = new object[]
            {
                Item(new { text }), Item(new { documentId = id, textHash }), Item(new { documentId = id, textHash = DocumentRecord.TextHash(text + "。") }),
                Item(new { documentId = new string('0', 64), textHash }), Item(new { documentId = "QZMARK7", textHash }),
            },
        }), ct);

        Assert.Equal((lines[0]["reading"]!.ToJsonString(), lines[0]["digests"]!.ToJsonString()), (lines[1]["reading"]!.ToJsonString(), lines[1]["digests"]!.ToJsonString()));
        Assert.Equal([Problem(2, "PAGE_NOT_HELD"), Problem(3, "PAGE_NOT_HELD"), Problem(4, "PAGE_NOT_HELD")], lines[2..].Select(line => line.ToJsonString()));

        static object Item(object text) => new { texts = new[] { text }, names = new[] { "張文華" } };
    }

    private sealed class Failing : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<TaggedSpan> Tag(string text) => text.Contains("今日", StringComparison.Ordinal) ? throw new InvalidOperationException($"The tagger failed on {text}") : [];
        public bool EventInputFits(string form, string sentence) => true;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    [Fact]
    public async Task An_item_the_news_model_fails_on_is_named_the_other_is_read_and_nothing_of_the_request_is_logged()
    {
        var log = new EveryLog();
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<INewsModel>(new Failing()), "Trace", "Production");
        using var client = host.CreateClient();

        var lines = await ReadTextAsync(client, Body(Items), TestContext.Current.CancellationToken);

        Assert.Equal(Problem(0, "ITEM_NOT_READ"), lines[0].ToJsonString());
        Assert.Equal(("CONVICTED", 2), ((string?)lines[1]["reading"]!["stage"], lines[1]["digests"]!.AsArray().Count));
        Assert.Contains(log.Entries, e => e.Contains("readText: an item could not be read (System.InvalidOperationException)", StringComparison.Ordinal));
        string[] request = ["張文華", "Chang Wen-hua", "起訴", "判決", "審理", "\\u5F35", "\\u5f35"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
    }

    private const string Text = """{"text":"檢方起訴。"}""", Named = "\"names\":[\"張文華\"]";

    [Theory]
    [InlineData("null", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[]}""", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{101}]}""", """[{"parameter":"items","problem":"COUNT"}]""")]
    [InlineData("""{"items":[null]}""", """[{"item":0,"parameter":"item","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[null],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{}],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{"documentId":"a"}],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{"text":"a","documentId":"a","textHash":"b"}],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}}},{"texts":[{{Text}}]}]}""", """[{"item":1,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],"names":[" "]}]}""", """[{"item":0,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData($$"""{"items":[{"texts":[{"text":"{over}"}],{{Named}}}]}""", """[{"item":0,"parameter":"texts","problem":"SIZE"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}},{{Text}}],{{Named}},"publishedOn":[null]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"COUNT"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}},"publishedOn":[{"year":2026,"month":13}]}]}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}}}],"asOf":"2026-13-01"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}},"digestonly":true}]}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}},"publishedOn":[{"year":1,"month":1,"day":1}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}},"publishedOn":[{"year":1985}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData($$"""{"items":[{"texts":[{{Text}}],{{Named}}}],"asOf":"1900-01-01"}""", """[{"parameter":"asOf","problem":"RANGE"}]""")]
    public async Task A_request_that_cannot_be_read_is_invalid(string body, string errors)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();
        body = body.Replace("{over}", new string('字', 5 * 1024 * 1024 + 1), StringComparison.Ordinal)
            .Replace("{101}", string.Join(',', Enumerable.Repeat($$"""{"texts":[{{Text}}],{{Named}}}""", 101)), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", Aml.Core.SharedKernel.Codes.SharedCodes.Table.Find("INVALID_REQUEST")!.Name), ((string?)problem["type"], (string?)problem["title"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), problem["errors"]), problem["errors"]!.ToJsonString());
    }
}
