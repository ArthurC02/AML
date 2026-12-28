using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Hosting.Host;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.Search;

namespace Aml.Api.Cases;

internal static class CasesConfiguration
{
    public static void AddCases(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        services.AddSingleton(AnalysisConfiguration.Read(configuration));
        services.AddSingleton<ICaseStore, CaseStore>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<ProfileLineage>(sp, HostSetup.AppVersion));
        services.AddSingleton<IdentityRules>();
        services.AddSingleton<CaseReading>();
        services.AddSingleton<CaseService>();
        services.AddSingleton<StoredCases>();
        services.AddSingleton<ICaseInputFiles, TxtCaseReader>();
        services.AddSingleton<CaseDocumentReanalysis>();
        services.AddSingleton<CaseCandidates>();
        services.AddSingleton<CaseInputGathering>();
        services.AddSingleton<CaseIntake>();
        services.AddSingleton<BatchService>();
        services.AddExceptionHandler<CaseInputProblemHandler>();
        services.AddExceptionHandler<RevisionConflictProblemHandler>();
        AddJobs(services, configuration, batchOptions);
    }

    private static void AddJobs(IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        var caseDocuments = configuration.GetSection("CaseDocuments");
        var caseDocumentsOptions = new CaseDocumentsOptions
        {
            MaxWait = TimeSpan.FromMinutes(caseDocuments.GetValue<double?>("MaxWaitMinutes") ?? 60),
            DocumentWait = TimeSpan.FromSeconds(caseDocuments.GetValue<double?>("DocumentWaitSeconds") ?? 30),
        };
        caseDocumentsOptions.Validate(batchOptions.Timeout);
        services.AddSingleton(caseDocumentsOptions);
        var lookupOptions = configuration.GetSection("JudgmentLookup").Get<JudgmentLookupOptions>() ?? new JudgmentLookupOptions();
        lookupOptions.Validate();
        services.AddSingleton(lookupOptions);
        var wait = new SourceWait(TimeSpan.FromHours(configuration.GetValue<double?>("CaseWorkflow:MaxWaitHours") ?? 4), batchOptions.RetryDelay);
        wait.Validate();
        services.AddSingleton(wait);
        services.AddSingleton<JudgmentLookupStore>();
        services.AddSingleton<IJudgmentLookupStore>(sp => sp.GetRequiredService<JudgmentLookupStore>());
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<JudgmentLookupStore>());

        AddJob<CaseAnalysisJob>(services);
        AddJob<CaseDocumentsService>(services);
        AddWorkflow(services, configuration.GetValue<bool?>("CaseWorkflow:Automatic") ?? true);
    }

    private static void AddWorkflow(IServiceCollection services, bool automatic)
    {
        var searches = services.Any(s => s.ServiceType == typeof(SearchService));
        if (searches) AddJob<CaseSearchJob>(services);
        var looksUp = services.Any(s => s.ServiceType == typeof(IJudgmentLookup));
        if (looksUp) AddJob<CaseLookupJob>(services);
        services.AddSingleton(automatic ? new CaseWorkflow(looksUp, searches) : CaseWorkflow.OnRequestOnly);
        AddJob<CaseAdvanceJob>(services);
    }

    private static void AddJob<T>(IServiceCollection services) where T : class, IJobHandler
    {
        services.AddSingleton<T>();
        services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<T>());
    }
}
