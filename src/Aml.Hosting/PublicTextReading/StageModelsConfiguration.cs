using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static class StageModelsConfiguration
{
    public static void AddStageModels(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        services.AddSingleton(sp => ReadingLog.ObserveNoAnswers(sp.GetRequiredService<ILogger<ReadingLog>>()));
        services.AddSingleton(sp => ReadingLog.ObservePageJudgments(sp.GetRequiredService<ILogger<ReadingLog>>()));
        services.AddSingleton<StageModels>();
        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
            services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
        if (stageModels["LlmUrl"] is not { Length: > 0 } llmUrl) return;

        var limits = LlmLimits(stageModels, batchOptions);
        var llmModel = stageModels["LlmModel"] is { Length: > 0 } tag ? tag : throw new InvalidOperationException("StageModels:LlmUrl needs StageModels:LlmModel.");
        var http = new HttpClient { BaseAddress = new Uri(llmUrl), Timeout = limits.Call };
        if (JudgesPages(stageModels)) AddPageJudge(services, http, llmModel);
        var secondLook = AddsSecondLook(services, stageModels) ? new OllamaSecondLookReader(http, llmModel) : null;
        services.AddSingleton<IStageReader>(sp => new OllamaStageReader(http, llmModel, limits)
        {
            SecondLook = secondLook is null ? null : new(sp.GetRequiredService<IStageEmbedding>(), secondLook.ReadAsync),
        });
    }

    private static StageLimits LlmLimits(IConfigurationSection stageModels, BatchOptions batchOptions)
    {
        var llmTimeout = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmTimeoutSeconds") ?? 60);
        if (llmTimeout <= TimeSpan.Zero || llmTimeout >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmTimeoutSeconds must be above zero and below Batch:Timeout.");
        var llmBudget = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmBudgetSeconds") ?? 90);
        if (llmBudget < llmTimeout || llmBudget >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmBudgetSeconds must be at least StageModels:LlmTimeoutSeconds and below Batch:Timeout.");
        return new(llmTimeout, llmBudget);
    }

    public static void RequireServedJudgmentVersion(this IConfiguration configuration)
    {
        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["LlmUrl"] is { Length: > 0 } && JudgesPages(stageModels) && OllamaPageJudge.VersionOf(stageModels["LlmModel"]!).Length > PageJudgments.MaxVersionLength)
            throw new InvalidOperationException($"StageModels:LlmModel gives a page judgment version over {PageJudgments.MaxVersionLength} characters; name the model by a shorter tag, or set StageModels:PageJudgment to false.");
    }

    private static bool JudgesPages(IConfigurationSection stageModels) => stageModels.GetValue<bool?>("PageJudgment") != false;

    private static void AddPageJudge(IServiceCollection services, HttpClient http, string llmModel) =>
        services.AddSingleton<IPageJudge>(sp =>
            new OllamaPageJudge(http, llmModel, ReadingLog.ObservePageJudgeFailures(sp.GetRequiredService<ILogger<ReadingLog>>())));

    private static bool AddsSecondLook(IServiceCollection services, IConfigurationSection stageModels)
    {
        if (stageModels.GetValue<bool?>("SecondLook") == false || stageModels["ClassifierDirectory"] is not { Length: > 0 }
            || stageModels["EmbeddingDirectory"] is not { Length: > 0 } embeddingDirectory)
            return false;
        services.AddSingleton<IStageEmbedding>(_ => new OnnxStageEmbedding(embeddingDirectory));
        return true;
    }
}
