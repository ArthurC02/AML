using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

public static class StageModelsConfiguration
{
    public static void AddStageModels(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        AddObservers(services);
        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
            services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
        if (stageModels["LlmUrl"] is not { Length: > 0 } llmUrl) return;

        var (llmTimeout, llmBudget) = LlmLimits(stageModels, batchOptions);
        var llmModel = stageModels["LlmModel"] is { Length: > 0 } tag ? tag : throw new InvalidOperationException("StageModels:LlmUrl needs StageModels:LlmModel.");
        var http = new HttpClient { BaseAddress = new Uri(llmUrl), Timeout = llmTimeout };
        var llm = new OllamaStageReader(http, llmModel);
        if (JudgesPages(stageModels)) AddPageJudge(services, http, llmModel);
        var followUp = AddsSecondLook(services, stageModels) ? new OllamaSecondLookReader(http, llmModel) : null;
        services.AddSingleton<IStageReader>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<LoggingStageReader>>();
            var model = followUp is null ? null : new StageSecondLookModel(sp.GetRequiredService<IStageEmbedding>(), followUp.ReadAsync,
                (e, elapsed) => LoggingStageReader.SecondLookNoAnswer(logger, StageReaderNames.SecondLook, e.GetType().Name, elapsed.TotalMilliseconds));
            return new BudgetedStageReader(llm.Name, llm.Read, llmTimeout, llmBudget, llm.ReadAsync, model);
        });
    }

    private static void AddObservers(IServiceCollection services)
    {
        services.AddSingleton(sp =>
        {
            var (logger, clock) = (sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>());
            return new StageObservers(reader => new LoggingStageReader(reader, logger, clock), LoggingStageReader.ObserveCalls(logger, clock));
        });
        services.AddSingleton(sp => LoggingStageReader.ObservePageJudgments(sp.GetRequiredService<ILogger<LoggingStageReader>>()));
    }

    private static (TimeSpan Timeout, TimeSpan Budget) LlmLimits(IConfigurationSection stageModels, BatchOptions batchOptions)
    {
        var llmTimeout = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmTimeoutSeconds") ?? 60);
        if (llmTimeout <= TimeSpan.Zero || llmTimeout >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmTimeoutSeconds must be above zero and below Batch:Timeout.");
        var llmBudget = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmBudgetSeconds") ?? 90);
        if (llmBudget < llmTimeout || llmBudget >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmBudgetSeconds must be at least StageModels:LlmTimeoutSeconds and below Batch:Timeout.");
        return (llmTimeout, llmBudget);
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
            new OllamaPageJudge(http, llmModel, LoggingStageReader.ObservePageJudgeFailures(sp.GetRequiredService<ILogger<LoggingStageReader>>())));

    private static bool AddsSecondLook(IServiceCollection services, IConfigurationSection stageModels)
    {
        if (stageModels.GetValue<bool?>("SecondLook") == false || stageModels["ClassifierDirectory"] is not { Length: > 0 }
            || stageModels["EmbeddingDirectory"] is not { Length: > 0 } embeddingDirectory)
            return false;
        services.AddSingleton<IStageEmbedding>(_ => new OnnxStageEmbedding(embeddingDirectory));
        return true;
    }
}
