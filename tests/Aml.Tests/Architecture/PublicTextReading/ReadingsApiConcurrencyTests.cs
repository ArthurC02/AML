extern alias platform;

using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.DependencyInjection;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(NewsStageReading), typeof(StageModels))]
public sealed class ReadingsApiConcurrencyTests
{
    private static readonly (string[], string[]) Indicted = (["檢方今日起訴張文華。"], ["張文華"]), Convicted = (["法院判處張文華有期徒刑一年。"], ["張文華"]);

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

    private static List<string?> Codes(JsonNode line) => [.. line["reading"]!["reasonCodes"]!.AsArray().Select(c => (string?)c)];

    private static string? Llm(JsonNode line) => (string?)line["reading"]!["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!["stage"];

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

        var line = Assert.Single(await ReadTextAsync(client, Body(Indicted), ct));

        Assert.DoesNotContain("STAGE_READER_NO_ANSWER", Codes(line));
        Assert.Equal("INDICTED", Llm(line));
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

        var lines = await ReadTextAsync(client, Body(Indicted, (["檢方起訴張文華涉嫌詐欺。"], ["張文華"])), ct);

        Assert.Single(llm.Calls);
        Assert.Equal((false, true), (Codes(lines[0]).Contains("STAGE_READER_NO_ANSWER"), Codes(lines[1]).Contains("STAGE_READER_NO_ANSWER")));
        Assert.Equal(("INDICTED", null), (Llm(lines[0]), Llm(lines[1])));
    }

    [Fact]
    public async Task An_item_s_line_is_written_while_another_item_is_still_read()
    {
        var ct = TestContext.Current.CancellationToken;
        var last = new TaskCompletionSource<StageAnswer?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var llm = FakeStageReader.Llm(call => call.Text == Convicted.Item1[0] ? last.Task : Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)));
        await using var host = new PlatformHost(s => s.AddSingleton<IStageReader>(llm));
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/readings") { Content = Body(Indicted, Convicted) };

        using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        using var reader = new StreamReader(await answer.Content.ReadAsStreamAsync(ct));

        Assert.Equal("0", (string?)JsonNode.Parse((await reader.ReadLineAsync(ct))!)!["item"]);
        last.SetResult(new(LegalStage.Convicted));
        Assert.Equal("1", (string?)JsonNode.Parse((await reader.ReadLineAsync(ct))!)!["item"]);
        Assert.Equal(End, await reader.ReadLineAsync(ct));
    }
}
