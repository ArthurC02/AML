using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Aml.Contracts.Json;
using Aml.Hosting.Host;
using Aml.Platform.Host;
using Aml.Platform.PublicTextReading;
using Aml.Platform.Roles;

var builder = WebApplication.CreateBuilder(args);
var role = PlatformRole.Of(builder.Configuration);
builder.AddHostDefaults("aml-platform", PlatformProblemTexts.Of, echoRequestPath: false, recordRequestId: true);
DocumentStream.AddDocumentLinesSchema(builder.Services);
builder.Services.AddProblemSchema();
builder.Services.AddSingleton(TimeProvider.System);
// Only the database adds a check: a service of the cloud answers whenever it can serve, its bucket not asked, since an outage of
// the storage is not mended by restarting every instance.
builder.Services.AddHealthChecks();
role.Compose(builder);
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
// Nothing here authenticates the caller (docs/plan/architecture-review.md#identity-and-authorization).
app.MapHealthChecks("/health");
role.Map(app);

app.Run();

public partial class Program;
