using System.Text.Json.Serialization;
using Aml.Hosting.Host;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Roles;

var builder = WebApplication.CreateBuilder(args);
var role = PlatformRole.Of(builder.Configuration);
builder.AddHostDefaults("aml-platform", PlatformProblemTexts.Of, echoRequestPath: false, recordRequestId: true);
DocumentStream.AddDocumentLinesSchema(builder.Services);
builder.Services.AddProblemSchema();
builder.Services.AddHealthChecks();
role.Compose(builder);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

var app = builder.Build();
RequestLineLogging.ThrowIfOn(app.Services.GetRequiredService<ILoggerFactory>());
app.UseRequestLine();
app.Use((context, next) => context.Request.QueryString.HasValue
    ? ProblemResponses.Of(ProblemResponses.InvalidRequest, "The request has a query string; no operation takes one.", "Send the request without a query string.",
        new { parameter = "query", problem = "NOT_ALLOWED" }).ExecuteAsync(context)
    : next(context));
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
app.MapHealthChecks("/health");
role.Map(app);

app.Run();

public partial class Program;
