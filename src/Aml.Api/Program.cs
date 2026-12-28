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
builder.AddHostDefaults(new("aml-api", code => Aml.Core.Cases.Codes.CodeCatalog.Find("PROBLEM", code) is { } entry ? (entry.Name, entry.Description) : null, KnowsRequestsById: false));

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MemoryBufferThreshold = Uploads.MaxBytes);

builder.Services.AddDatabase(builder.Configuration, "aml.db");
var batchOptions = builder.Configuration.ReadBatchOptions();
batchOptions.Validate();
builder.Services.AddSingleton(NameFrequencyConfiguration.Read(builder.Configuration));
builder.Services.AddSingleton(MatchWeightConfiguration.Read(builder.Configuration));
if (!builder.Services.AddPlatformReadings(builder.Configuration, batchOptions))
{
    builder.Services.AddNewsModel(builder.Configuration);
    builder.Services.AddStageModels(builder.Configuration, batchOptions);
    builder.Services.AddSingleton<INewsStageReadings, InProcessNewsStageReadings>();
    builder.Services.AddDocumentReading();
    builder.Services.AddGroundingSearch(builder.Configuration);
}
else
{
    builder.Services.AddDocumentJobOwner();
}
builder.Services.AddLists();
builder.Services.AddSearchRuns(builder.Configuration, batchOptions);
builder.Services.AddCases(builder.Configuration, batchOptions);
builder.Services.AddCaseReport(builder.Configuration);
builder.Services.AddJobWorker(batchOptions);
builder.Services.AddExceptionHandler<PlatformUnavailableProblemHandler>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.TypeInfoResolver = o.SerializerOptions.TypeInfoResolver?
        .WithAddedModifier(RequestFields.RefuseUnknown(typeof(BatchItemRequest), typeof(FindCasesRequest), typeof(SearchProfilesRequest), typeof(DocumentRequest),
            typeof(CaseUploadForm), typeof(ReanalysisForm)));
    o.SerializerOptions.AllowDuplicateProperties = false;
});
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<UnknownFieldProblemHandler>();
builder.Services.AddProblemSchema();

var app = builder.Build();
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
MatchWeightConfiguration.LogInForce(app.Logger, app.Services.GetRequiredService<Aml.Core.IdentityAdjudication.MatchWeights.FellegiSunterParameters>());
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
app.UseRateLimiter();
app.MapHealthChecks("/health");
app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "AML PoC"));

var api = app.MapGroup(BusinessApi.Root).ProducesProblems(StatusCodes.Status500InternalServerError);
api.MapCases();
api.MapBatches();
api.MapProfiles();
api.MapNewsDocuments();
api.MapCaseSearches();
api.MapSearches();
api.MapCaseLookups();
api.MapCodes();

app.Run();

public partial class Program;
