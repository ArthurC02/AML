using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Contracts.Json;
using Aml.Core.PublicTextReading;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Search;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Stages;

var builder = WebApplication.CreateBuilder(args);
builder.AddHostDefaults("aml-platform", PlatformProblemTexts.Of, echoRequestPath: false, recordRequestId: true);
DocumentStream.AddDocumentLinesSchema(builder.Services);
builder.Services.AddSingleton(TimeProvider.System);
// Batch:Timeout also bounds the language-model budget: the bank's analysis awaits this answer within its own deadline.
var batchOptions = builder.Configuration.GetSection("Batch").Get<BatchOptions>() ?? new BatchOptions();
batchOptions.Validate();
builder.Services.AddStageModels(builder.Configuration, batchOptions, servesJudgments: true);
// The items of one request are one analysis: one language-model budget, the questions in item order.
builder.Services.AddSingleton<INewsStageReadings, InProcessNewsStageReadings>();
// The bank's schema, but only the page and job tables are ever written: no Case, list or customer reaches it.
builder.Services.AddDatabase(builder.Configuration, "aml-platform.db");
builder.Services.AddNewsModel(builder.Configuration);
builder.Services.AddSingleton<AttachedNewsReadings>();
builder.Services.AddPageReading();
// Nothing of a search is kept: the bank keeps the run, and fetches the pages it keeps by readUrls.
builder.Services.AddWebSearchProvider(builder.Configuration);
builder.Services.AddJobWorker(batchOptions);
// FETCH_PAGE's handler alone (AddPageReading): the other job types are dead-lettered JOB_NOT_ON_THIS_HOST, an unknown type INVALID_PAYLOAD.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    foreach (var c in AmlJson.Options.Converters) o.SerializerOptions.Converters.Add(c);
    o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?.WithAddedModifier(AmlJson.CoreMembers);
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
app.UseRequestLine();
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
app.UseProblemAnswers();
// Nothing authenticates the caller (docs/plan/architecture-review.md#identity-and-authorization).
app.MapHealthChecks("/health");
app.MapOpenApi();
app.MapReadings();
app.MapDocuments();
app.MapSearches();

app.Run();

public partial class Program;
