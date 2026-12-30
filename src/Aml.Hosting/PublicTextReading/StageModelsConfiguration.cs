using System.Net.Http.Headers;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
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
        services.AddSingleton(sp => ReadingLog.ObservePageAssessments(sp.GetRequiredService<ILogger<ReadingLog>>()));
        services.AddSingleton<StageModels>();
        var stageModels = configuration.GetSection("StageModels");
        if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
            services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
        if (stageModels["LlmUrl"] is not { Length: > 0 } llmUrl) return;

        var limits = LlmLimits(stageModels, batchOptions);
        var chat = CreateChat(stageModels, CreateHttpClient(stageModels, llmUrl, limits.Call));
        if (AssessesPages(stageModels)) AddPageAssessor(services, chat);
        services.AddSingleton<IArticleFactReader>(new LlmArticleFactReader(chat, limits));
        services.AddSingleton<ArticleFactReadings>();
        var secondLook = AddsSecondLook(services, stageModels) ? new LlmSecondLookReader(chat) : null;
        services.AddSingleton<IStageReader>(sp => new LlmStageReader(chat, limits)
        {
            SecondLook = secondLook is null ? null : new(sp.GetRequiredService<IStageEmbedding>(), secondLook.ReadAsync, secondLook.Version),
        });
    }

    private static LlmChat CreateChat(IConfigurationSection stageModels, HttpClient http)
    {
        var model = stageModels["LlmModel"] is { Length: > 0 } tag ? tag : throw new InvalidOperationException("StageModels:LlmUrl needs StageModels:LlmModel.");
        var atOnce = stageModels.GetValue<int?>("LlmConcurrency") ?? 8;
        if (atOnce < 1) throw new InvalidOperationException("StageModels:LlmConcurrency must be at least 1.");
        return new LlmChat(http, model, ReadHeaderSetting(stageModels, "LlmReasoningEffort")) { Turns = new(atOnce) };
    }

    private static HttpClient CreateHttpClient(IConfigurationSection stageModels, string llmUrl, TimeSpan llmTimeout)
    {
        var baseUri = new Uri(llmUrl);
        var http = new HttpClient { BaseAddress = baseUri, Timeout = llmTimeout };
        if (ReadHeaderSetting(stageModels, "LlmApiKey") is not { } apiKey) return http;
        if (baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.IsLoopback)
            throw new InvalidOperationException("StageModels:LlmApiKey requires https except on loopback.");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return http;
    }

    private static string? ReadHeaderSetting(IConfigurationSection stageModels, string name)
    {
        if (stageModels[name] is not { Length: > 0 } value) return null;
        if (!value.All(TextCharacters.IsVisibleAscii))
            throw new InvalidOperationException($"StageModels:{name} must be visible ASCII characters with no white space.");
        return value;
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
        if (stageModels["LlmUrl"] is { Length: > 0 } && AssessesPages(stageModels) && LlmPageAssessor.VersionOf(stageModels["LlmModel"]!).Length > PageAssessments.MaxVersionLength)
            throw new InvalidOperationException($"StageModels:LlmModel gives a page assessment version over {PageAssessments.MaxVersionLength} characters; name the model by a shorter tag, or set StageModels:PageAssessment to false.");
    }

    private static bool AssessesPages(IConfigurationSection stageModels) => stageModels.GetValue<bool?>("PageAssessment") != false;

    private static void AddPageAssessor(IServiceCollection services, LlmChat chat)
    {
        services.AddSingleton<IPageAssessor>(sp =>
            new LlmPageAssessor(chat, ReadingLog.ObservePageAssessorFailures(sp.GetRequiredService<ILogger<ReadingLog>>())));
        services.AddSingleton<PageAssessing>();
    }

    private static bool AddsSecondLook(IServiceCollection services, IConfigurationSection stageModels)
    {
        if (stageModels.GetValue<bool?>("SecondLook") == false || stageModels["ClassifierDirectory"] is not { Length: > 0 }
            || stageModels["EmbeddingDirectory"] is not { Length: > 0 } embeddingDirectory)
            return false;
        services.AddSingleton<IStageEmbedding>(_ => new OnnxStageEmbedding(embeddingDirectory));
        return true;
    }
}
