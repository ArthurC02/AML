using Aml.Core.Pages;
using Aml.Core.Screening.Stage;
using Aml.Infra.Models;
using Aml.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting;

/// <summary>The stage models under StageModels (watchlist-and-adverse-information.md#three-readers): the classifier, the
/// language model through Ollama, and the second look after the vote; and the observers that log a missing answer. Both
/// hosts compose them alike: the bank host for a Case's readings and a received page in the one-application mode, the
/// platform for <c>readText</c> and the pages of <c>readUrls</c>.</summary>
public static class StageModelsConfiguration
{
    /// <param name="servesJudgments">True on the platform host, whose page judgments the bank reads back (their version at most
    /// <see cref="PageJudgments.MaxVersionLength"/> characters, checked at the start).</param>
    public static void AddStageModels(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions, bool servesJudgments = false)
    {
        // Each reader of an analysis logs a missing answer (its name, the kind of failure, the time), never the text it was given.
        services.AddSingleton<StageReaderObserver>(sp =>
        {
            var (logger, clock) = (sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>());
            return reader => new LoggingStageReader(reader, logger, clock);
        });
        // The same for each call read ahead. These two stage observers are taken by InProcessNewsStageReadings (a Case's readings) and PageService.
        services.AddSingleton<StageCallObserver>(sp => LoggingStageReader.ObserveCalls(sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>()));
        // Each page's judgment, logged without its text or names: taken by PageService.
        services.AddSingleton(sp => LoggingStageReader.ObservePageJudgments(sp.GetRequiredService<ILogger<LoggingStageReader>>()));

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
        // The page judgment of a received page (external-sources.md#page-judgment): the same server, model and per-call timeout.
        if (stageModels.GetValue<bool?>("PageJudgment") != false)
        {
            // The bank refuses a judgment from the platform whose version is longer (PlatformDocuments): on the host that serves
            // judgments to another, such a judge stops the start, not every page. A judgment kept in process is not read back so.
            if (servesJudgments && OllamaPageJudge.VersionOf(llmModel).Length > PageJudgments.MaxVersionLength)
                throw new InvalidOperationException($"StageModels:LlmModel gives a page judgment version over {PageJudgments.MaxVersionLength} characters; name the model by a shorter tag, or set StageModels:PageJudgment to false.");
            services.AddSingleton<IPageJudge>(sp =>
                new OllamaPageJudge(http, llmModel, LoggingStageReader.ObservePageJudgeFailures(sp.GetRequiredService<ILogger<LoggingStageReader>>())));
        }
        // A Case's and a received page's calls are awaited before their pure reading (InProcessNewsStageReadings, PageService).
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
