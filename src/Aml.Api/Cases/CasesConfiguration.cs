using Aml.Hosting.Host;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Api.Cases;

internal static class CasesConfiguration
{
    public static void AddCases(this IServiceCollection services, IConfiguration configuration, BatchOptions batchOptions)
    {
        services.AddSingleton(AnalysisConfiguration.Read(configuration));
        services.AddSingleton<ICaseStore, CaseStore>();
        services.AddSingleton<ProfileLineage>();
        services.AddSingleton(sp => ActivatorUtilities.CreateInstance<CaseService>(sp, HostSetup.AppVersion));
        services.AddSingleton<StoredCases>();
        services.AddSingleton<ICaseInputFiles, TxtCaseReader>();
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
        var casePages = configuration.GetSection("CasePages");
        var casePagesOptions = new CasePagesOptions
        {
            MaxWait = TimeSpan.FromMinutes(casePages.GetValue<double?>("MaxWaitMinutes") ?? 60),
            PageWait = TimeSpan.FromSeconds(casePages.GetValue<double?>("PageWaitSeconds") ?? 30),
        };
        casePagesOptions.Validate(batchOptions.Timeout);
        services.AddSingleton(casePagesOptions);
        var lookupOptions = configuration.GetSection("JudgmentLookup").Get<JudgmentLookupOptions>() ?? new JudgmentLookupOptions();
        lookupOptions.Validate();
        services.AddSingleton(lookupOptions);
        services.AddSingleton<JudgmentLookupStore>();
        services.AddSingleton<IJudgmentLookupStore>(sp => sp.GetRequiredService<JudgmentLookupStore>());
        services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<JudgmentLookupStore>());

        // FETCH_PAGE's handler comes with AddPageReading, in process only.
        AddJob<CaseAnalysisJob>(services);
        AddJob<CaseSearchJob>(services);
        AddJob<CasePagesService>(services);
        AddJob<CaseLookupJob>(services);
    }

    private static void AddJob<T>(IServiceCollection services) where T : class, IJobHandler
    {
        services.AddSingleton<T>();
        services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<T>());
    }
}
