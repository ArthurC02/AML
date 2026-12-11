using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Models;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.PublicTextReading;

/// <summary>StageModels:* (watchlist-and-adverse-information.md#three-readers), composed alike by both hosts.</summary>
public static class StageModelsConfiguration
{
    /// <param name="servesJudgments">True on the platform host, whose page judgments the bank reads back.</param>
    public static void AddStageModels(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions, bool servesJudgments = false)
    {
        services.AddSingleton<StageReaderObserver>(sp =>
        {
            var (logger, clock) = (sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>());
            return reader => new LoggingStageReader(reader, logger, clock);
        });
        services.AddSingleton<StageCallObserver>(sp => LoggingStageReader.ObserveCalls(sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => LoggingStageReader.ObservePageJudgments(sp.GetRequiredService<ILogger<LoggingStageReader>>()));

        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
            services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
        if (stageModels["LlmUrl"] is not { Length: > 0 } llmUrl) return;

        // Below the batch deadline: a slow server costs the Case its answers instead of timing out the job.
        var llmTimeout = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmTimeoutSeconds") ?? 60);
        if (llmTimeout <= TimeSpan.Zero || llmTimeout >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmTimeoutSeconds must be above zero and below Batch:Timeout.");
        var llmBudget = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmBudgetSeconds") ?? 90);
        if (llmBudget < llmTimeout || llmBudget >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmBudgetSeconds must be at least StageModels:LlmTimeoutSeconds and below Batch:Timeout.");
        var llmModel = stageModels["LlmModel"] is { Length: > 0 } tag ? tag : throw new InvalidOperationException("StageModels:LlmUrl needs StageModels:LlmModel.");
        var http = new HttpClient { BaseAddress = new Uri(llmUrl), Timeout = llmTimeout };
        var llm = new OllamaStageReader(http, llmModel);
        if (stageModels.GetValue<bool?>("PageJudgment") != false)
        {
            // The bank refuses a longer judgment version from the platform: here it stops the start, not every page.
            if (servesJudgments && OllamaPageJudge.VersionOf(llmModel).Length > PageJudgments.MaxVersionLength)
                throw new InvalidOperationException($"StageModels:LlmModel gives a page judgment version over {PageJudgments.MaxVersionLength} characters; name the model by a shorter tag, or set StageModels:PageJudgment to false.");
            services.AddSingleton<IPageJudge>(sp =>
                new OllamaPageJudge(http, llmModel, LoggingStageReader.ObservePageJudgeFailures(sp.GetRequiredService<ILogger<LoggingStageReader>>())));
        }
        OllamaSecondLookReader? followUp = null;
        if (stageModels.GetValue<bool?>("SecondLook") != false && stageModels["ClassifierDirectory"] is { Length: > 0 }
            && stageModels["EmbeddingDirectory"] is { Length: > 0 } embeddingDirectory)
        {
            services.AddSingleton<IStageEmbedding>(_ => new OnnxStageEmbedding(embeddingDirectory));
            followUp = new OllamaSecondLookReader(http, llmModel);
        }
        services.AddSingleton<IStageReader>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<LoggingStageReader>>();
            var model = followUp is null ? null : new StageSecondLookModel(sp.GetRequiredService<IStageEmbedding>(), followUp.ReadAsync,
                (e, elapsed) => LoggingStageReader.SecondLookNoAnswer(logger, StageReaderNames.SecondLook, e.GetType().Name, elapsed.TotalMilliseconds));
            return new BudgetedStageReader(llm.Name, llm.Read, llmTimeout, llmBudget, llm.ReadAsync, model);
        });
    }
}
