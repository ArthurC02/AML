using Aml.Core.Ports;
using Aml.Core.Screening.Stage;
using Aml.Infra.Models;
using Aml.Services;

namespace Aml.Api;

/// <summary>The stage models under StageModels (watchlist-and-adverse-information.md#three-readers): the classifier, the
/// language model through Ollama, and the second look after the vote.</summary>
internal static class StageModelsConfiguration
{
    public static void AddStageModels(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
            services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
        if (stageModels["LlmUrl"] is not { Length: > 0 } llmUrl) return;

        // One call's timeout, and the budget of all calls in one analysis of a Case, below the batch deadline: a slow server
        // costs the Case its language-model answers instead of timing out the job (docs/decisions.md#sources-and-list-types).
        var llmTimeout = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmTimeoutSeconds") ?? 60);
        if (llmTimeout <= TimeSpan.Zero || llmTimeout >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmTimeoutSeconds must be above zero and below Batch:Timeout.");
        var llmBudget = TimeSpan.FromSeconds(stageModels.GetValue<double?>("LlmBudgetSeconds") ?? 90);
        if (llmBudget < llmTimeout || llmBudget >= batchOptions.Timeout)
            throw new InvalidOperationException("StageModels:LlmBudgetSeconds must be at least StageModels:LlmTimeoutSeconds and below Batch:Timeout.");
        var llmModel = stageModels["LlmModel"] is { Length: > 0 } tag ? tag : throw new InvalidOperationException("StageModels:LlmUrl needs StageModels:LlmModel.");
        var http = new HttpClient { BaseAddress = new Uri(llmUrl), Timeout = llmTimeout };
        var llm = new OllamaStageReader(http, llmModel);
        // A Case's and a received page's calls are awaited before their pure reading (CaseService, PageService).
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
