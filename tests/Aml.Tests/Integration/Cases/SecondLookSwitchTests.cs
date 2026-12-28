using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Core.PublicTextReading.Stages.LegalStage;
using static Aml.Tests.Integration.Cases.AttachedNewsCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class SecondLookSwitchTests
{
    private const string Graph = "CAg6rgESD0Fsd2F5c0NvbnZpY3RlZCoSCAEQAUIGbG9naXRzSgQAAIA/WiEKCWlucHV0X2lkcxIUChIIBxIOCgIIAQoIEgZsZW5ndGhaJgoOYXR0ZW50aW9uX21hc2sSFAoSCAcSDgoCCAEKCBIGbGVuZ3RoWiYKDnRva2VuX3R5cGVfaWRzEhQKEggHEg4KAggBCggSBmxlbmd0aGIUCgZsb2dpdHMSCgoICAESBAoCCAFCAhAN";

    private sealed record StageModels(string ClassifierDirectory, string LlmUrl, string SecondLook, string? EmbeddingDirectory);

    private static async Task WriteClassifierAsync(string directory, CancellationToken ct)
    {
        await File.WriteAllBytesAsync(Path.Combine(directory, "model.onnx"), Convert.FromBase64String(Graph), ct);
        await File.WriteAllTextAsync(Path.Combine(directory, "vocab.txt"), "[PAD]\n[unused1]\n[unused2]\n[UNK]\n[CLS]\n[SEP]\n", ct);
        await File.WriteAllTextAsync(Path.Combine(directory, "labels.json"), """{"labels":["CONVICTED"],"max_length":256}""", ct);
    }

    private static WebApplication Ollama(Action called)
    {
        var upstream = WebApplication.CreateSlimBuilder();
        upstream.Logging.ClearProviders();
        upstream.WebHost.UseUrls("http://127.0.0.1:0");
        var ollama = upstream.Build();
        ollama.MapPost("/v1/chat/completions", (System.Text.Json.Nodes.JsonObject asked) =>
        {
            if ((string?)asked["response_format"]!["json_schema"]!["name"] != "article_facts") called();
            return Results.Json(new { choices = new[] { new { message = new { content = """{"persons":[{"id":"1","stage":"CONVICTED","quote":""}]}""" } } } });
        });
        return ollama;
    }

    private static WebApplicationFactory<Program> Reading(ApiHost api, StageModels models) => api.WithWebHostBuilder(b => b
        .UseSetting("StageModels:ClassifierDirectory", models.ClassifierDirectory)
        .UseSetting("StageModels:LlmUrl", models.LlmUrl)
        .UseSetting("StageModels:LlmModel", "gemma4")
        .UseSetting("StageModels:SecondLook", models.SecondLook)
        .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StageModels:EmbeddingDirectory"] = models.EmbeddingDirectory,
        })));

    [Theory]
    [InlineData("false", true)]
    [InlineData("true", false)]
    public async Task The_host_keeps_the_first_vote_when_the_switch_is_off_or_the_embedding_directory_is_absent(string enabled, bool embeddingConfigured)
    {
        var ct = TestContext.Current.CancellationToken;
        var calls = 0;
        await using var ollama = Ollama(() => Interlocked.Increment(ref calls));
        await ollama.StartAsync(ct);
        var directory = Directory.CreateTempSubdirectory("aml-stage-test-").FullName;
        try
        {
            await WriteClassifierAsync(directory, ct);
            await using var api = new ApiHost();
            await using var host = Reading(api, new(directory, ollama.Urls.Single() + "/v1", enabled, embeddingConfigured ? directory : null));
            await AssertFirstVoteStandsAsync(host.Services, ct);
            Assert.Equal(1, calls);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task AssertFirstVoteStandsAsync(IServiceProvider services, CancellationToken ct)
    {
        using var classifier = Assert.Single(services.GetServices<IStageReader>().OfType<OnnxStageClassifier>());
        var service = new CaseRuns(services.GetRequiredService<ICaseStore>(), services.GetRequiredService<CaseService>(), TimeProvider.System);
        var c = await service.CreateAsync("second-look-off", new TriggerEventId("analyze"), Input(Indicts), ct);
        var condition = Assert.Single(Assert.Single((await services.GetRequiredService<ICaseStore>().GetAnalysisAsync(c.CaseId, 1, ct))!.Result.Alerts).Conditions);

        Assert.Equal((Unknown, StageBasis.VoteMajority), (condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal([StageVote.ReadersDisagree], condition.ReasonCodes);
        Assert.Equal([("rules", (LegalStage?)Indicted), ("classifier", Convicted), ("llm", Convicted)],
            condition.StageReaders!.Select(r => (r.Reader, r.Stage)));
    }
}
