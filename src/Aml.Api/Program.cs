using System.Text.Json.Serialization.Metadata;
using Aml.Api.Cases;
using Aml.Api.Host;
using Aml.Api.IdentityAdjudication;
using Aml.Api.PartiesAndLists;
using Aml.Api.PublicTextReading;
using Aml.Api.Search;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Hosting.Host;
using Aml.Hosting.PublicTextReading;
using Aml.Hosting.Search;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Stages;

var builder = WebApplication.CreateBuilder(args);
builder.AddHostDefaults("aml-api", code => Aml.Core.Cases.Codes.CodeCatalog.Find("PROBLEM", code) is { } entry ? (entry.Name, entry.Description) : null);

// In memory: a temp file would hold customer data in plain text and outlive a crash. A larger file is buffered until refused.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MemoryBufferThreshold = Uploads.MaxBytes);

builder.Services.AddDatabase(builder.Configuration, "aml.db");
var batchOptions = builder.Configuration.ReadBatchOptions();
batchOptions.Validate();
builder.Services.AddSingleton(NameFrequencyConfiguration.Read(builder.Configuration));
builder.Services.AddSingleton(MatchWeightConfiguration.Read(builder.Configuration));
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
builder.Services.AddLists();
// The search run, the judgment lookup and a Case's PIN_CASE_PAGES job are this host's in either mode.
builder.Services.AddSearchRuns(builder.Configuration, batchOptions);
builder.Services.AddCases(builder.Configuration, batchOptions);
builder.Services.AddCaseReport(builder.Configuration);
builder.Services.AddJobWorker(batchOptions);
builder.Services.AddExceptionHandler<PlatformUnavailableProblemHandler>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?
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
