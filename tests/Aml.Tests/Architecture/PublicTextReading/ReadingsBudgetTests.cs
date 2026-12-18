extern alias platform;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>readText on the platform's host (platform-contract.md): the items of one request spend one language-model budget.</summary>
[Architecture(typeof(BudgetedStageReader))]
public sealed class ReadingsBudgetTests
{
    private static StringContent Body(IEnumerable<(string[] Texts, string[] Names)> items) =>
        new(JsonSerializer.Serialize(new { items = items.Select(i => new { texts = i.Texts, names = i.Names }) }), Encoding.UTF8, "application/json");

    [Fact]
    public async Task The_items_of_one_request_spend_one_language_model_budget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        var calls = 0;
        // The first call takes 89 of the 90 seconds: less than BudgetedStageReader.MinCall is left for the second item's.
        var llm = new BudgetedStageReader(StageReaderNames.LanguageModel, (_, _, _) => new(LegalStage.Indicted), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90),
            (_, _, _, _) =>
            {
                calls++;
                clock.Advance(TimeSpan.FromSeconds(89));
                return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
            });
        await using var host = new PlatformHost(s => s.AddSingleton<TimeProvider>(clock).AddSingleton<IStageReader>(llm));
        using var client = host.CreateClient();

        using var answer = await client.PostAsync("/v1/readings", Body([(["檢方今日起訴張文華。"], ["張文華"]), (["檢方起訴張文華涉嫌詐欺。"], ["張文華"])]), ct);

        var readings = JsonNode.Parse(await answer.Content.ReadAsStringAsync(ct))!["readings"]!.AsArray();
        Assert.Equal(1, calls);
        Assert.Equal((false, true), (Codes(readings[0]!).Contains("STAGE_READER_NO_ANSWER"), Codes(readings[1]!).Contains("STAGE_READER_NO_ANSWER")));
        Assert.Equal(("INDICTED", null), ((string?)Llm(readings[0]!)["stage"], (string?)Llm(readings[1]!)["stage"]));

        static List<string?> Codes(JsonNode reading) => [.. reading["reasonCodes"]!.AsArray().Select(c => (string?)c)];
        static JsonNode Llm(JsonNode reading) => reading["stageReaders"]!.AsArray().Single(r => (string?)r!["reader"] == StageReaderNames.LanguageModel)!;
    }
}
