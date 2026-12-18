extern alias platform;

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// readText on the platform's host (platform-contract.md): the digests are read while the stage readings are awaited.
/// </summary>
[Architecture(typeof(NewsStageReading))]
public sealed class ReadingsApiConcurrencyTests
{
    private static StringContent Body(IEnumerable<(string[] Texts, string[] Names)> items) =>
        new(JsonSerializer.Serialize(new { items = items.Select(i => new { texts = i.Texts, names = i.Names }) }), Encoding.UTF8, "application/json");

    /// <summary>Tags nothing; tells the test it was asked.</summary>
    private sealed class Signalling(TaskCompletionSource asked) : INewsModel
    {
        public string Version => "signalling";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            asked.TrySetResult();
            return [];
        }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    // The news model reads the digests while the stage readings are awaited, as the one application's warm-up does: the
    // language model's answer is held until the news model has been asked. Read one after the other, the answer would wait
    // for a question not yet asked, and the language model's answer would go missing.
    [Fact]
    public async Task The_digests_are_read_while_the_stage_readings_are_awaited()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var llm = new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(LegalStage.Indicted), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            async (_, _, _, token) =>
            {
                await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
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

}
