using Aml.Api;
using Aml.Api.Endpoints;
using Aml.Core.Cases;
using Aml.Services.Ports;
using Aml.Core.Screening;
using Aml.Core.Subjects;
using Aml.Hosting;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Txt;
using Aml.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
// The request size limit (Api:MaxRequestBytes), the hosting log filter, the OpenAPI document, problems and telemetry.
builder.AddHostDefaults("aml-api");
var workbookConcurrency = builder.Configuration.GetValue<int?>("Api:WorkbookConcurrency") ?? 16;
var workbookQueue = builder.Configuration.GetValue<int?>("Api:WorkbookQueue") ?? 64;
// Checked at the start, before the database is touched, not on the first workbook request: a limit that cannot work
// would turn every one into a 500.
if (workbookConcurrency < 1 || workbookQueue < 0)
    throw new InvalidOperationException("Api:WorkbookConcurrency must be at least 1 and Api:WorkbookQueue at least 0.");

// An upload file up to the accepted size stays in memory: a temp file on disk would hold customer data in plain text and
// outlive a crash. A larger file is still buffered to disk until it is refused.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MemoryBufferThreshold = Uploads.MaxBytes);

builder.Services.AddDatabase(builder.Configuration, "aml.db");
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICaseStore, CaseStore>();
var batchOptions = builder.Configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
batchOptions.Validate();
builder.Services.AddSingleton(NameFrequencyConfiguration.Read(builder.Configuration));
builder.Services.AddSingleton(MatchWeightConfiguration.Read(builder.Configuration));
// The analysis date is the bank's local date (Analysis:TimeZone, default Asia/Taipei), given to CaseService.
builder.Services.AddSingleton(AnalysisConfiguration.Read(builder.Configuration));
// A Case's stage readings, the digests of its attached news and the received pages: from the public-data platform when
// Platform:Url is set (platform-contract.md), which then reads the texts with its own models and fetches, reads and keeps the
// pages, and this host composes no stage model and no news model, reads no StageModels:* or NewsModels:* setting and keeps no
// page; else read here with the stage models and the news model, and the pages fetched, read and kept in this host's database
// by its own FETCH_PAGE jobs (the one-application mode). CaseService, given the readings, uses no stage model itself.
if (!builder.Services.AddPlatformReadings(builder.Configuration, batchOptions))
{
    builder.Services.AddNewsModel(builder.Configuration);
    // The stage models are optional too: each one configured votes with the rules on the stage in attached news (StageVote);
    // none configured, the rules alone give it.
    builder.Services.AddStageModels(builder.Configuration, batchOptions);
    builder.Services.AddSingleton<INewsStageReadings, InProcessNewsStageReadings>();
    builder.Services.AddPageReading();
    // The grounding search's provider (Search:Provider); with Platform:Url the platform searches (searchWeb) with its own,
    // and this host composes none and reads no Search:Provider or Search:Gemini:* setting.
    builder.Services.AddWebSearchProvider(builder.Configuration);
}
// The search run itself (queries, allowlist, found-page gate, the Case's re-analysis) is this host's in either mode.
builder.Services.AddSearchRuns(builder.Configuration, batchOptions);
builder.Services.AddSingleton<ISearchStore, SearchStore>();
// A Case's URLs (pageUrls) and its PIN_CASE_PAGES job, this host's in either mode, over the IReceivedPages composed above.
var casePages = builder.Configuration.GetSection("CasePages");
var casePagesOptions = new CasePagesOptions
{
    MaxWait = TimeSpan.FromMinutes(casePages.GetValue<double?>("MaxWaitMinutes") ?? 60),
    PageWait = TimeSpan.FromSeconds(casePages.GetValue<double?>("PageWaitSeconds") ?? 30),
};
casePagesOptions.Validate(batchOptions.Timeout);
builder.Services.AddSingleton(casePagesOptions);
builder.Services.AddSingleton<CasePagesService>();
builder.Services.AddSingleton(sp => ActivatorUtilities.CreateInstance<CaseService>(sp, HostSetup.AppVersion));
builder.Services.AddJobWorker(batchOptions);
builder.Services.AddSingleton<Func<IReadOnlyDictionary<string, string>, CaseInput>>(TxtCaseReader.ReadFiles);
// A batch item's unusable files are INVALID_INPUT; any other exception of the reader is a fault and is retried.
builder.Services.AddSingleton<CaseFilesReader>(files =>
{
    try
    {
        return TxtCaseReader.ReadFiles(files);
    }
    catch (CaseInputException)
    {
        return null;
    }
});
builder.Services.AddSingleton<BatchService>();
builder.Services.AddSingleton<IListStore, ListStore>();
builder.Services.AddSingleton<Func<string, SourceProfile>>(TxtCaseReader.ParseProfile);
builder.Services.AddSingleton<UnreadableInput>(CaseInputException.IsUnreadable);
builder.Services.AddSingleton<ProfileExportText>(TxtCaseReader.ProfileExportText);
builder.Services.AddSingleton<ListService>();
builder.Services.AddExceptionHandler<CaseInputProblemHandler>();
builder.Services.AddExceptionHandler<ListChangingProblemHandler>();
builder.Services.AddExceptionHandler<PlatformUnavailableProblemHandler>();
// Workbooks are built a few at a time and the rest wait in a short queue; past it the answer is 429. Per instance, not per user:
// a per-user limit needs authentication.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = (ctx, _) =>
    {
        ctx.HttpContext.Response.Headers.RetryAfter = "1";
        return ValueTask.CompletedTask;
    };
    o.AddConcurrencyLimiter(CasesEndpoints.WorkbookLimit, l =>
    {
        l.PermitLimit = workbookConcurrency;
        l.QueueLimit = workbookQueue;
        l.QueueProcessingOrder = System.Threading.RateLimiting.QueueProcessingOrder.OldestFirst;
    });
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var c in CaseJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
});

var app = builder.Build();
// A setting that turns a framework line with the URL, its query or a body back on, for any provider, stops the start.
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
MatchWeightConfiguration.LogInForce(app.Logger, app.Services.GetRequiredService<Aml.Core.Identity.FellegiSunterParameters>());
// API answers hold personal data: no cache keeps them, and no browser reads them as another type. Set as the response starts,
// since the exception handler clears headers set before it.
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

app.MapCases();
app.MapBatches();
app.MapProfiles();
app.MapPages();
app.MapSearches();
app.MapCodes();

app.Run();

public partial class Program;
