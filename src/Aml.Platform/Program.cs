using System.Text.Json.Serialization;
using Aml.Core.Cases;
using Aml.Services.Ports;
using Aml.Core.Screening;
using Aml.Hosting;
using Aml.Platform;
using Aml.Services;

var builder = WebApplication.CreateBuilder(args);
// The request size limit (Api:MaxRequestBytes), the framework log filter (RequestLineLogging), the OpenAPI document, problems
// and telemetry, as the bank host; but no problem or span gives a caller's path either.
builder.AddHostDefaults("aml-platform", echoRequestPath: false);
DocumentStream.AddDocumentLinesSchema(builder.Services);
builder.Services.AddSingleton(TimeProvider.System);
// The stage models from the same StageModels:* settings as the bank host's one-application mode; their language-model
// budget is checked against Batch:Timeout there too, the deadline of the bank's analysis this answer is awaited in.
var batchOptions = builder.Configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
batchOptions.Validate();
// It serves its page judgments to the bank, which reads back a version of at most 200 characters: a longer one stops the start.
builder.Services.AddStageModels(builder.Configuration, batchOptions, servesJudgments: true);
// The items of one request are one analysis's requests: one call, one language-model budget, the questions in item order.
builder.Services.AddSingleton<INewsStageReadings, InProcessNewsStageReadings>();
// The received pages (readUrls, getDocument, getDocuments): public data, kept in the platform's own SQLite file (Database:ConnectionString).
// It has the bank's schema, but only its page and job tables are ever written: no Case, list or customer reaches it.
builder.Services.AddDatabase(builder.Configuration, "aml-platform.db");
// The news model (NewsModels:Directory) reads the digests readText answers and the received pages; the bank host in the
// platform mode composes none.
builder.Services.AddNewsModel(builder.Configuration);
builder.Services.AddPageReading();
// The grounding search's provider (searchWeb) from this host's own Search:Provider, Search:Gemini:* and Search:TimeoutSeconds.
// Nothing of a search is kept: the bank keeps the run, and fetches the pages it keeps by readUrls.
builder.Services.AddWebSearchProvider(builder.Configuration);
builder.Services.AddJobWorker(batchOptions);
// The worker runs FETCH_PAGE only, with the bank host's retry, deadline, dead letter and shutdown: there is no Case service
// here, so any other job type is dead-lettered (JOB_NOT_ON_THIS_HOST).
builder.Services.AddSingleton(sp => new BatchService(sp.GetRequiredService<IJobStore>(), cases: null, read: null, batchOptions, sp.GetRequiredService<TimeProvider>(),
    pages: sp.GetRequiredService<PageService>()));
// The readings as CaseJson writes them: enum names, no null field.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var c in CaseJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();
// A setting that turns request-line logging back on, for any provider, stops the start (RequestLineLogging).
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
// No operation takes a query, and a query may hold anything: it is refused before anything is read.
app.Use((context, next) => context.Request.QueryString.HasValue
    ? ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request has a query string; no operation takes one.", "Send the request without a query string.",
        new { parameter = "query", problem = "NOT_ALLOWED" }).ExecuteAsync(context)
    : next(context));
// An answer is a reading of the caller's texts or a page: no cache keeps it, and no browser reads it as another type.
app.Use((context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Task.CompletedTask;
    });
    return next(context);
});
// A request the server cannot take (a body over the limit) is answered as the client's problem, not logged as a server error.
app.UseProblemAnswers();
// The caller's service identity (the bank's connector, one service identity over TLS, platform-contract.md#operating-it) is
// to be checked here, before any operation, once the scheme is decided with the infrastructure code. Nothing checks it yet.
app.MapHealthChecks("/health");
app.MapOpenApi();
app.MapReadings();
app.MapDocuments();
app.MapSearches();

app.Run();

public partial class Program;
