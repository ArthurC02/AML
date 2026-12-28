extern alias platform;

using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.PublicTextReading;

[EndToEnd(typeof(NewsStageReading))]
public sealed class ReadingsApiTests
{
    private sealed class Model(string name, bool answers = true) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) =>
            !answers ? null : new(text.Contains("起訴", StringComparison.Ordinal) ? LegalStage.Indicted : LegalStage.Convicted);
    }

    private static readonly (string[] Texts, string[] Names)[] Items =
    [
        (["檢方今日起訴張文華，指其涉嫌詐欺。"], ["張文華"]),
        (["張文華詐欺案，法院判決有罪確定。", "張文華另案仍在審理。"], ["張文華", "Chang Wen-hua"]),
    ];

    private static StringContent Body(IEnumerable<(string[] Texts, string[] Names)> items) =>
        new(JsonSerializer.Serialize(new { items = items.Select(i => new { texts = i.Texts, names = i.Names }) }), Encoding.UTF8, "application/json");

    [Fact]
    public async Task Two_items_are_read_in_order_as_the_stage_reading_reads_them_with_the_same_readers()
    {
        var ct = TestContext.Current.CancellationToken;
        IStageReader[] readers = [new Model(StageReaderNames.Classifier), new Model(StageReaderNames.LanguageModel)];
        await using var host = new PlatformHost(s => Array.ForEach(readers, r => s.AddSingleton(r)));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body(Items), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        var body = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var expected = JsonSerializer.SerializeToNode(Items.Select(i => NewsStageReading.Read(i.Texts, i.Names, readers)), AmlJson.Options);
        Assert.Equal(2, (int)body["schemaVersion"]!);
        Assert.True(JsonNode.DeepEquals(expected, body["readings"]), body["readings"]!.ToJsonString());
        Assert.Equal(["INDICTED", "CONVICTED"], body["readings"]!.AsArray().Select(r => (string?)r!["stage"]));
        var digests = JsonSerializer.SerializeToNode(Items.Select(i => i.Texts.Select(t => NewsDigests.ReadDigest(new(t), i.Names))), AmlJson.Options);
        Assert.True(JsonNode.DeepEquals(digests, body["digests"]), body["digests"]!.ToJsonString());
    }

    private static FakeNewsModel NewsModel() =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", 0.9f));

    [Fact]
    public async Task Each_text_s_digest_is_read_with_the_platform_s_news_model_and_dates_and_a_digest_only_item_asks_no_stage_model()
    {
        var ct = TestContext.Current.CancellationToken;
        var (stage, model) = (new Counting(), NewsModel());
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(stage).AddSingleton<INewsModel>(model));
        using var client = host.CreateClient();
        const string body = """{"items":[{"texts":["檢方5月20日起訴張文華。","張文華去年遭搜索。"],"names":["張文華"],"publishedOn":[{"year":2026,"month":5,"day":21},null]},"""
            + """{"texts":["法院判處張文華有期徒刑一年。"],"names":["張文華"],"digestOnly":true}],"asOf":"2026-12-05"}""";

        using var answer = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var read = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        var asOf = new DateOnly(2026, 12, 5);
        IReadOnlyList<NewsDigestReading>[] expected =
        [
            [NewsDigests.ReadDigest(new("檢方5月20日起訴張文華。", new PartialDate(2026, 5, 21), asOf), ["張文華"], model), NewsDigests.ReadDigest(new("張文華去年遭搜索。", null, asOf), ["張文華"], model)],
            [NewsDigests.ReadDigest(new("法院判處張文華有期徒刑一年。", null, asOf), ["張文華"], model)],
        ];
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected, AmlJson.Options), read["digests"]), read["digests"]!.ToJsonString());
        Assert.Equal(("ner:test ev:test", 2026, 5), ((string?)read["digests"]![0]![0]!["model"]!["version"], (int)read["digests"]![0]![0]!["events"]![0]!["dateValue"]!["year"]!,
            (int)read["digests"]![0]![0]!["events"]![0]!["dateValue"]!["month"]!));
        Assert.Null(read["readings"]![1]);
        Assert.Equal(["檢方5月20日起訴張文華。", "張文華去年遭搜索。"], stage.Asked);
    }

    private sealed class Counting : IStageReader
    {
        public ConcurrentQueue<string> Asked { get; } = new();
        public string Name => StageReaderNames.Classifier;
        public StageAnswer? Read(string text, IReadOnlyList<string> names)
        {
            Asked.Enqueue(text);
            return null;
        }
    }

    private sealed class Failing : INewsModel
    {
        public string Version => "failing";
        public IReadOnlyList<TaggedSpan> Tag(string text) => throw new InvalidOperationException("The tagger failed.");
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => throw new InvalidOperationException("The tagger failed.");
    }

    [Fact]
    public async Task A_news_model_that_fails_answers_500_and_nothing_of_the_request_is_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new EveryLog();
        await using var host = new PlatformHost(s => s.AddSingleton<ILoggerProvider>(log).AddSingleton<INewsModel>(new Failing()), "Trace", "Production");
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body(Items), ct);

        Assert.Equal(HttpStatusCode.InternalServerError, answer.StatusCode);
        var problem = await answer.Content.ReadAsStringAsync(ct);
        Assert.Contains(log.Entries, e => e.Contains("The tagger failed.", StringComparison.Ordinal));
        string[] request = ["張文華", "Chang Wen-hua", "起訴", "判決", "審理", "\\u5F35", "\\u5f35"];
        Assert.DoesNotContain(log.Entries, e => request.Any(r => e.Contains(r, StringComparison.Ordinal)));
        Assert.DoesNotContain(request, r => problem.Contains(r, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("null", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[]}""", """[{"parameter":"items","problem":"MISSING"}]""")]
    [InlineData("""{"items":[null]}""", """[{"item":0,"parameter":"item","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":[],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":[null],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]},{"texts":["檢方起訴。"]}]}""", """[{"item":1,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":[" "]}]}""", """[{"item":0,"parameter":"names","problem":"MISSING"}]""")]
    [InlineData("""{"items":[{"texts":["{over}"],"names":["張文華"]}]}""", """[{"item":0,"parameter":"texts","problem":"SIZE"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。","法院判決。"],"names":["張文華"],"publishedOn":[null]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"COUNT"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"],"publishedOn":[{"year":2026,"month":13}]}]}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]}],"asOf":"2026-13-01"}""", """[{"parameter":"body","problem":"MALFORMED"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"],"digestonly":true}]}""", """[{"parameter":"body","problem":"UNKNOWN_FIELD"}]""")]
    [InlineData("""{"items":[{"texts":["張文華去年遭起訴。"],"names":["張文華"],"publishedOn":[{"year":1,"month":1,"day":1}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"],"publishedOn":[{"year":1985}]}]}""", """[{"item":0,"parameter":"publishedOn","problem":"RANGE"}]""")]
    [InlineData("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]}],"asOf":"1900-01-01"}""", """[{"parameter":"asOf","problem":"RANGE"}]""")]
    public async Task A_request_that_cannot_be_read_is_invalid(string body, string errors)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = new PlatformHost();
        using var client = host.CreateClient();
        body = body.Replace("{over}", new string('字', 5 * 1024 * 1024 + 1), StringComparison.Ordinal);

        using var answer = await client.PostAsync("/v1/readings", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var problem = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("/api/v1/codes/INVALID_REQUEST", Aml.Core.SharedKernel.ProblemCodes.InvalidRequestEntry.Name), ((string?)problem["type"], (string?)problem["title"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(errors), problem["errors"]), problem["errors"]!.ToJsonString());
    }
}
