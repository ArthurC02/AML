using System.Text.Json.Serialization.Metadata;
using Aml.Api.Cases;
using Aml.Api.Host;
using Aml.Api.IdentityAdjudication;
using Aml.Api.PartiesAndLists;
using Aml.Api.PublicTextReading;
using Aml.Api.Search;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Report.Xlsx;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Jobs;
using Aml.Infra.PartiesAndLists.Persistence;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.AddHostDefaults("aml-api", code => Aml.Core.Cases.Codes.CodeCatalog.Find("PROBLEM", code) is { } entry ? (entry.Name, entry.Description) : null);
var reportConcurrency = builder.Configuration.GetValue<int?>("Api:ReportConcurrency") ?? 16;
var reportQueue = builder.Configuration.GetValue<int?>("Api:ReportQueue") ?? 64;
// Checked at the start: a limit that cannot work would turn every report request into a 500.
if (reportConcurrency < 1 || reportQueue < 0)
    throw new InvalidOperationException("Api:ReportConcurrency must be at least 1 and Api:ReportQueue at least 0.");

// In memory: a temp file would hold customer data in plain text and outlive a crash. A larger file is buffered until refused.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MemoryBufferThreshold = Uploads.MaxBytes);

builder.Services.AddDatabase(builder.Configuration, "aml.db");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICaseStore, CaseStore>();
var batchOptions = builder.Configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
batchOptions.Validate();
builder.Services.AddSingleton(NameFrequencyConfiguration.Read(builder.Configuration));
builder.Services.AddSingleton(MatchWeightConfiguration.Read(builder.Configuration));
builder.Services.AddSingleton(AnalysisConfiguration.Read(builder.Configuration));
// With Platform:Url the platform reads, keeps the pages and searches, and this host composes no model, keeps no page and
// reads no StageModels:* or NewsModels:* setting, nor the search's provider and allowlist (platform-contract.md).
if (!builder.Services.AddPlatformReadings(builder.Configuration, batchOptions))
{
    builder.Services.AddNewsModel(builder.Configuration);
    builder.Services.AddStageModels(builder.Configuration, batchOptions);
    builder.Services.AddSingleton<INewsStageReadings, InProcessNewsStageReadings>();
    builder.Services.AddPageReading();
    builder.Services.AddGroundingSearch(builder.Configuration);
}
else
{
    builder.Services.AddPageJobOwner();
}
// The search run, the judgment lookup and a Case's PIN_CASE_PAGES job are this host's in either mode.
builder.Services.AddSearchRuns(builder.Configuration, batchOptions);
builder.Services.AddSingleton<SearchStore>();
builder.Services.AddSingleton<ISearchStore>(sp => sp.GetRequiredService<SearchStore>());
builder.Services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<SearchStore>());
builder.Services.AddSingleton<JudgmentLookupStore>();
builder.Services.AddSingleton<IJudgmentLookupStore>(sp => sp.GetRequiredService<JudgmentLookupStore>());
builder.Services.AddSingleton<IJobOwner>(sp => sp.GetRequiredService<JudgmentLookupStore>());
var casePages = builder.Configuration.GetSection("CasePages");
var casePagesOptions = new CasePagesOptions
{
    MaxWait = TimeSpan.FromMinutes(casePages.GetValue<double?>("MaxWaitMinutes") ?? 60),
    PageWait = TimeSpan.FromSeconds(casePages.GetValue<double?>("PageWaitSeconds") ?? 30),
};
casePagesOptions.Validate(batchOptions.Timeout);
builder.Services.AddSingleton(casePagesOptions);
builder.Services.AddSingleton<CasePagesService>();
var lookupOptions = builder.Configuration.GetSection("JudgmentLookup").Get<JudgmentLookupOptions>() ?? new JudgmentLookupOptions();
lookupOptions.Validate();
builder.Services.AddSingleton(lookupOptions);
builder.Services.AddSingleton<CaseSearchJob>();
builder.Services.AddSingleton<CaseLookupJob>();
builder.Services.AddSingleton<ProfileLineage>();
builder.Services.AddSingleton(sp => ActivatorUtilities.CreateInstance<CaseService>(sp, HostSetup.AppVersion));
builder.Services.AddSingleton<StoredCases>();
builder.Services.AddJobWorker(batchOptions);
builder.Services.AddSingleton<BatchService>();
builder.Services.AddSingleton<ICaseInputFiles, TxtCaseReader>();
builder.Services.AddSingleton<CaseAnalysisJob>();
// The job handlers this host runs; FETCH_PAGE's comes with AddPageReading, in process only.
builder.Services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<CaseAnalysisJob>());
builder.Services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<CaseSearchJob>());
builder.Services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<CasePagesService>());
builder.Services.AddSingleton<IJobHandler>(sp => sp.GetRequiredService<CaseLookupJob>());
builder.Services.AddSingleton<IListStore, ListStore>();
builder.Services.AddSingleton<IProfileExports, ProfileExportReader>();
builder.Services.AddSingleton<ListService>();
builder.Services.AddSingleton<CaseCandidates>();
builder.Services.AddSingleton<CaseInputGathering>();
builder.Services.AddSingleton<CaseIntake>();
// The Case report's sinks, a format each (GET /api/v1/cases/{caseId}/report?format=).
builder.Services.AddSingleton<ICaseReportSink, XlsxReportSink>();
builder.Services.AddExceptionHandler<CaseInputProblemHandler>();
builder.Services.AddExceptionHandler<RevisionConflictProblemHandler>();
builder.Services.AddExceptionHandler<ListChangingProblemHandler>();
builder.Services.AddExceptionHandler<PlatformUnavailableProblemHandler>();
// Per instance, not per user: a per-user limit needs authentication.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (ctx, _) =>
    {
        ctx.HttpContext.Response.Headers.RetryAfter = "1";
        return ValueTask.CompletedTask;
    };
    o.AddConcurrencyLimiter(CaseReportEndpoints.ReportLimit, l =>
    {
        l.PermitLimit = reportConcurrency;
        l.QueueLimit = reportQueue;
        l.QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst;
    });
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var c in AmlJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
    o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?.WithAddedModifier(AmlJson.CoreMembers)
        .WithAddedModifier(RequestFields.RefuseUnknown(typeof(BatchItemRequest), typeof(FindCasesRequest), typeof(SearchProfilesRequest), typeof(PageRequest),
            typeof(CaseUploadForm), typeof(ReanalysisForm)));
    // Else the last of a repeated field wins, and an earlier pageIds is dropped without a word.
    o.SerializerOptions.AllowDuplicateProperties = false;
});
// Else a body that does not bind is answered without its reason, which UnknownFieldProblemHandler reads.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<UnknownFieldProblemHandler>();
builder.Services.AddProblemSchema();

var app = builder.Build();
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
MatchWeightConfiguration.LogInForce(app.Logger, app.Services.GetRequiredService<Aml.Core.IdentityAdjudication.MatchWeights.FellegiSunterParameters>());
// API answers hold personal data. Set as the response starts, since the exception handler clears headers set before it.
app.Use((context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Task.CompletedTask;
        });
    return next(context);
});
app.UseProblemAnswers();
app.UseRateLimiter(); // after UseStatusCodePages, so a 429 gets a problem body
app.MapHealthChecks("/health");
app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "AML PoC"));

var api = app.MapGroup(BusinessApi.Root).ProducesProblems(StatusCodes.Status500InternalServerError);
api.MapCases();
api.MapBatches();
api.MapProfiles();
api.MapPages();
api.MapCaseSearches();
api.MapSearches();
api.MapCaseLookups();
api.MapCodes();

app.Run();

public partial class Program;
