using System.Globalization;
using System.Net;
using Aml.Api;
using Aml.Api.Endpoints;
using Aml.Api.Workers;
using Aml.Core.Cases;
using Aml.Core.Codes;
using Aml.Core.NameStatistics;
using Aml.Core.Pages;
using Aml.Core.Ports;
using Aml.Core.Subjects;
using Aml.Infra.Html;
using Aml.Infra.Jobs;
using Aml.Infra.Models;
using Aml.Infra.Persistence;
using Aml.Infra.Persistence.Repositories;
using Aml.Infra.Txt;
using Aml.Infra.Web;
using Aml.Services;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// A batch carries many files as JSON text (CJK escapes to 6 bytes a character), so the body limit is above Kestrel's 30 MB default.
const long DefaultMaxRequestBytes = 100L * 1024 * 1024;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = builder.Configuration.GetValue<long?>("Api:MaxRequestBytes") ?? DefaultMaxRequestBytes);
var workbookConcurrency = builder.Configuration.GetValue<int?>("Api:WorkbookConcurrency") ?? 16;
var workbookQueue = builder.Configuration.GetValue<int?>("Api:WorkbookQueue") ?? 64;
// Checked at the start, before the database is touched, not on the first workbook request: a limit that cannot work
// would turn every one into a 500.
if (workbookConcurrency < 1 || workbookQueue < 0)
    throw new InvalidOperationException("Api:WorkbookConcurrency must be at least 1 and Api:WorkbookQueue at least 0.");

// The hosting "Request starting/finished" lines carry the full URL, and a query (subjectRef=, a searched name) is personal
// data: they are kept out of the default log level. Configuration (Logging:LogLevel) still overrides this.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
// An upload file up to the accepted size stays in memory: a temp file on disk would hold customer data in plain text and
// outlive a crash. A larger file is still buffered to disk until it is refused.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MemoryBufferThreshold = Uploads.MaxBytes);

var db = new SqliteDatabase(builder.Configuration["Database:ConnectionString"] ?? "Data Source=aml.db");
db.Upgrade();
builder.Services.AddSingleton(db);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ICaseStore, CaseStore>();
// The news models are optional: without NewsModels:Directory the digest is read by rules alone (docs/decisions.md#licences).
if (builder.Configuration["NewsModels:Directory"] is { Length: > 0 } modelDirectory)
    builder.Services.AddSingleton<INewsModel>(new OnnxNewsModel(modelDirectory));
// The stage models are optional too: each one configured votes with the rules on the stage in attached news (StageVote);
// none configured, the rules alone give it.
var batchOptions = builder.Configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
batchOptions.Validate();
// The common-name guard's two numbers per country with name statistics (docs/feature/identity-adjudication.md#direct-name-and-birth-match):
// NameFrequency:<CC>:DependenceFactor, a number in 1..1000, and NameFrequency:<CC>:MaxNamesakes, a whole number in
// 1..1000000, the profile's defaults when absent; the country code in any case (tw is TW). Anything else under
// NameFrequency is refused, so a mistyped key cannot leave the defaults silently in force: a country without a name
// statistics profile, another key under a country, or a value where a section belongs.
var nameFrequency = NameFrequencyPolicy.Default;
var nameFrequencySection = builder.Configuration.GetSection("NameFrequency");
if (nameFrequencySection.Value is { Length: > 0 } scalar)
    throw new InvalidOperationException($"NameFrequency must hold one section per country (NameFrequency:<CC>:DependenceFactor, NameFrequency:<CC>:MaxNamesakes), not the value '{scalar}'.");
foreach (var country in nameFrequencySection.GetChildren())
{
    var known = nameFrequency.For(country.Key) ?? throw new InvalidOperationException(
        $"NameFrequency:{country.Key} has no name statistics profile; countries with one: {string.Join(", ", nameFrequency.Countries.Select(c => c.Profile.Country))}.");
    string[] keys = [nameof(NameFrequencySettings.DependenceFactor), nameof(NameFrequencySettings.MaxNamesakes)];
    if (country.Value is { Length: > 0 } value)
        throw new InvalidOperationException($"NameFrequency:{country.Key} must hold {string.Join(" and ", keys)}, not the value '{value}'.");
    if (country.GetChildren().FirstOrDefault(k => !keys.Contains(k.Key, StringComparer.OrdinalIgnoreCase)) is { } unknown)
        throw new InvalidOperationException($"NameFrequency:{country.Key}:{unknown.Key} is not a setting; the settings are {string.Join(" and ", keys)}.");
    // A number is one value: an array, an object (an empty one too) or a sub-key (NameFrequency__TW__MaxNamesakes__value)
    // holds no value of its own and would leave the number unread.
    if (country.GetChildren().FirstOrDefault(k => k.Value is null || k.GetChildren().Any()) is { } nested)
        throw new InvalidOperationException($"NameFrequency:{country.Key}:{nested.Key} must be one number, not a section.");
    // Both numbers read alike: invariant culture, digits only (a decimal point for DependenceFactor), no sign, spaces or exponent.
    var factor = country[keys[0]] is not { } rawFactor ? known.Settings.DependenceFactor
        : double.TryParse(rawFactor, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var f)
            && f is >= NameFrequencySettings.MinDependenceFactor and <= NameFrequencySettings.MaxDependenceFactor ? f
        : throw new InvalidOperationException($"NameFrequency:{country.Key}:{keys[0]} must be a number in 1..1000, not '{rawFactor}'.");
    var limit = country[keys[1]] is not { } rawLimit ? known.Settings.MaxNamesakes
        : int.TryParse(rawLimit, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && m is >= NameFrequencySettings.MinMaxNamesakes and <= NameFrequencySettings.MaxMaxNamesakes ? m
        : throw new InvalidOperationException($"NameFrequency:{country.Key}:{keys[1]} must be a whole number in 1..1000000, not '{rawLimit}'.");
    nameFrequency = nameFrequency.With(country.Key, new NameFrequencySettings(factor, limit));
}
builder.Services.AddSingleton(nameFrequency);
var stageModels = builder.Configuration.GetSection("StageModels");
if (stageModels["ClassifierDirectory"] is { Length: > 0 } classifierDirectory)
    builder.Services.AddSingleton<IStageReader>(new OnnxStageClassifier(classifierDirectory));
if (stageModels["LlmUrl"] is { Length: > 0 } llmUrl)
{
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
    if (stageModels.GetValue<bool?>("SecondLook") != false && stageModels["ClassifierDirectory"] is { Length: > 0 }
        && stageModels["EmbeddingDirectory"] is { Length: > 0 } embeddingDirectory)
    {
        builder.Services.AddSingleton<IStageEmbedding>(_ => new OnnxStageEmbedding(embeddingDirectory));
        var followUp = new OllamaSecondLookReader(http, llmModel);
        var log = LoggerMessage.Define<string, string, double>(LogLevel.Warning, new EventId(0, "SecondLookNoAnswer"),
            "Stage reader {Reader} gave no answer ({Failure}) after {ElapsedMs:0} ms");
        builder.Services.AddSingleton<IStageReader>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<LoggingStageReader>>();
            var model = new StageSecondLookModel(sp.GetRequiredService<IStageEmbedding>(), followUp.ReadAsync,
                (e, elapsed) => log(logger, "second-look", e.GetType().Name, elapsed.TotalMilliseconds, null));
            return new BudgetedStageReader(llm.Name, llm.Read, llmTimeout, llmBudget, llm.ReadAsync, model);
        });
    }
    else builder.Services.AddSingleton<IStageReader>(new BudgetedStageReader(llm.Name, llm.Read, llmTimeout, llmBudget, llm.ReadAsync));
}
// Each reader of an analysis logs a missing answer (its name, the kind of failure, the time), never the text it was given.
builder.Services.AddSingleton<Func<IStageReader, IStageReader>>(sp =>
{
    var (logger, clock) = (sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>());
    return reader => new LoggingStageReader(reader, logger, clock);
});
// The same for each call read ahead; CaseService and PageService both take it.
builder.Services.AddSingleton(sp => LoggingStageReader.ObserveCalls(sp.GetRequiredService<ILogger<LoggingStageReader>>(), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<CaseService>();
builder.Services.AddSingleton<IJobStore, JobStore>();
builder.Services.AddSingleton(batchOptions);
// Long enough for running jobs to settle (JobWorker drains them); the host's default of 30 s is shorter than one job's deadline.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = batchOptions.ShutdownTimeout);
builder.Services.AddSingleton<Func<IReadOnlyDictionary<string, string>, CaseInput>>(TxtCaseReader.ReadFiles);
builder.Services.AddSingleton<BatchService>();
builder.Services.AddSingleton<IListStore, ListStore>();
builder.Services.AddSingleton<Func<string, SourceProfile>>(TxtCaseReader.ParseProfile);
builder.Services.AddSingleton<Func<string, string>>(TxtCaseReader.ProfileExportText);
builder.Services.AddSingleton<ListService>();
// Pages received by URL: fetched politely through the URL guard, which resolves every host with the system DNS.
builder.Services.AddSingleton<IPageStore, PageStore>();
builder.Services.AddSingleton(_ => new PoliteFetcher("Mozilla/5.0 (compatible; AmlPoC-research/0.1)", TimeSpan.FromSeconds(1), Dns.GetHostAddressesAsync));
builder.Services.AddSingleton<Func<Uri, CancellationToken, Task<PageFetch>>>(sp =>
{
    var fetcher = sp.GetRequiredService<PoliteFetcher>();
    return (url, ct) => WebPages.ReadAsync(fetcher, url, ct);
});
builder.Services.AddSingleton<PageService>();
builder.Services.AddHostedService<JobWorker>();
// A null field is left out of the views and revision records (CaseJson), so a property whose C# type can be null is never required.
builder.Services.AddOpenApi(o => o.AddSchemaTransformer((schema, ctx, ct) =>
{
    foreach (var property in ctx.JsonTypeInfo.Properties)
        if (property.IsGetNullable) schema.Required?.Remove(property.Name);
    // An enum component is shared: a parameter default of whichever record reached it first is not the enum's default.
    if (ctx.JsonTypeInfo.Type.IsEnum) schema.Default = null;
    return Task.CompletedTask;
}));
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
{
    var writtenByFramework = ctx.ProblemDetails.Type is null || ctx.ProblemDetails.Type.StartsWith("https://", StringComparison.Ordinal);
    if (writtenByFramework)
    {
        var status = ctx.ProblemDetails.Status ?? ctx.HttpContext.Response.StatusCode;
        var code = Problems.CodeOf(status);
        (ctx.ProblemDetails.Type, ctx.ProblemDetails.Title) = (Problems.Type(code), Problems.Title(code));
        ctx.ProblemDetails.Detail ??= CodeCatalog.Find(code)?.Description;
        ctx.ProblemDetails.Extensions.TryAdd("errors", new[] { new { method = ctx.HttpContext.Request.Method, path = ctx.HttpContext.Request.Path.Value } });
        ctx.ProblemDetails.Extensions.TryAdd("fix", Problems.Fix(status));
    }
});
builder.Services.AddExceptionHandler<CaseInputProblemHandler>();
builder.Services.AddExceptionHandler<ListChangingProblemHandler>();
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

builder.Services.AddHealthChecks().AddAsyncCheck("database", async ct =>
{
    await using var c = await db.OpenAsync(ct);
    await using var cmd = c.CreateCommand();
    cmd.CommandText = db.Sql["System.Ping"];
    await cmd.ExecuteScalarAsync(ct);
    return HealthCheckResult.Healthy();
});

var otel = builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("aml-api"))
    .WithTracing(t => t.AddAspNetCoreInstrumentation().AddSource(AmlTelemetry.Name))
    .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter(AmlTelemetry.Name))
    .WithLogging();
if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var c in CaseJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
});

var app = builder.Build();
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
app.UseExceptionHandler(new ExceptionHandlerOptions { StatusCodeSelector = e => e is BadHttpRequestException b ? b.StatusCode : StatusCodes.Status500InternalServerError });
app.UseStatusCodePages();
app.UseRateLimiter(); // after UseStatusCodePages, so a 429 gets a problem body
app.MapHealthChecks("/health");
app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "AML PoC"));

app.MapCases();
app.MapBatches();
app.MapProfiles();
app.MapPages();
app.MapCodes();

app.Run();

public partial class Program;
