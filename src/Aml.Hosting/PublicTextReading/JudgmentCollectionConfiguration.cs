using Aml.Infra.Net;
using Aml.Infra.PublicTextReading.JudicialYuan;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Judgments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Hosting.PublicTextReading;

public static class JudgmentCollectionConfiguration
{
    public static void AddPublicJudgments(this IServiceCollection services, IConfiguration configuration)
    {
        if (JudgmentApiSettings.Read(configuration["Judgments:User"], configuration["Judgments:Password"]) is not { } settings) return;
        services.AddHttpClient(JudgmentApi.HttpClientName, JudgmentApi.Configure).ConfigurePrimaryHttpMessageHandler(() => ServiceHandler.Create()).RemoveAllLoggers();
        services.AddSingleton<IPublicJudgments>(sp =>
            new JudgmentApi(sp.GetRequiredService<IHttpClientFactory>().CreateClient(JudgmentApi.HttpClientName), settings, sp.GetRequiredService<TimeProvider>()));
    }

    public static void AddJudgmentCollection(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddPublicJudgments(configuration);
        services.AddSingleton(Scope(configuration.GetSection("Judgments")));
        services.AddSingleton<JudgmentCollector>();
    }

    private static JudgmentScope Scope(IConfigurationSection section) => JudgmentScope.Of(Listed(section, "Kinds"), Listed(section, "Courts"))
        ?? throw new InvalidOperationException("Judgments:Kinds must be kind letters (M) and Judgments:Courts courts' three letters (TPD), a list each.");

    private static List<string> Listed(IConfigurationSection section, string key) => string.IsNullOrWhiteSpace(section[key]) ? section.GetSection(key).Get<List<string>>() ?? []
        : throw new InvalidOperationException($"Judgments:{key} must be a list, one entry a key (Judgments:{key}:0).");
}
