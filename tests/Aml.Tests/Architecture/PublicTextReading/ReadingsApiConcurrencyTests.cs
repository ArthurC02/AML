extern alias platform;

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(NewsStageReading), typeof(StageModels))]
public sealed class ReadingsApiConcurrencyTests
{
    private static StringContent Body(IEnumerable<(string[] Texts, string[] Names)> items) =>
        new(JsonSerializer.Serialize(new { items = items.Select(i => new { texts = i.Texts, names = i.Names }) }), Encoding.UTF8, "application/json");

    private sealed class Signalling(TaskCompletionSource asked) : INewsModel
    {
        public string Version => "signalling";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            asked.TrySetResult();
            return [];
        }
        public bool EventInputFits(string form, string sentence) => true;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    [Fact]
    public async Task The_digests_are_read_while_the_stage_readings_are_awaited()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var llm = FakeStageReader.Llm(async call =>
        {
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), call.Token);
            return new StageAnswer(LegalStage.Indicted);
        });
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(llm).AddSingleton<INewsModel>(new Signalling(asked)));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body([(["檢方今日起訴張文華。"], ["張文華"])]), ct);

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var reading = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["readings"]![0]!;
        Assert.DoesNotContain("STAGE_READER_NO_ANSWER", reading["reasonCodes"]!.AsArray().Select(c => (string?)c));
        Assert.Equal("INDICTED", (string?)reading["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!["stage"]);
    }

    [Fact]
    public async Task The_items_of_one_request_spend_one_language_model_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        var llm = FakeStageReader.Llm(_ =>
        {
            clock.Advance(TimeSpan.FromSeconds(89));
            return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
        });
        await using var host = new PlatformHost(s => s.AddSingleton<TimeProvider>(clock).AddSingleton<IStageReader>(llm));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body([(["檢方今日起訴張文華。"], ["張文華"]), (["檢方起訴張文華涉嫌詐欺。"], ["張文華"])]), ct);

        var readings = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["readings"]!.AsArray();
        Assert.Single(llm.Calls);
        Assert.Equal((false, true), (Codes(readings[0]!).Contains("STAGE_READER_NO_ANSWER"), Codes(readings[1]!).Contains("STAGE_READER_NO_ANSWER")));
        Assert.Equal(("INDICTED", null), ((string?)Llm(readings[0]!)["stage"], (string?)Llm(readings[1]!)["stage"]));

        static List<string?> Codes(JsonNode reading) => [.. reading["reasonCodes"]!.AsArray().Select(c => (string?)c)];
        static JsonNode Llm(JsonNode reading) => reading["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!;
    }
}
