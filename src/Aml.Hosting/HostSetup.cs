using Aml.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Aml.Hosting;

/// <summary>What both hosts set up alike: the request size limit, the log filter, the OpenAPI document, problems and telemetry.</summary>
public static class HostSetup
{
    private const int BytesPerMegabyte = 1024 * 1024;

    /// <summary>One uploaded file's limit, and so the longest text a Case can attach to a Profile (as characters, which a
    /// decoded file never has more of than bytes): the longest text readText reads, which a pinned page is held to as well.</summary>
    public const int MaxFileBytes = Aml.Infra.Platform.ReadTextItem.MaxTextLength;

    /// <summary>A batch carries many files as JSON text (CJK escapes to 6 bytes a character), so the body limit is above
    /// Kestrel's 30 MB default; Api:MaxRequestBytes overrides it.</summary>
    public const long DefaultMaxRequestBytes = 100L * BytesPerMegabyte;

    /// <param name="echoRequestPath">False: no problem response gives the request's path (only the matched route's
    /// template) and no request span records the path (the platform, whose callers' URLs are not its data). No request span
    /// of either host records the query.</param>
    public static void AddHostDefaults(this WebApplicationBuilder builder, string serviceName, bool echoRequestPath = true)
    {
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = builder.Configuration.GetValue<long?>("Api:MaxRequestBytes") ?? DefaultMaxRequestBytes);
        // The framework lines that carry the URL (a query holds a searched name or a subjectRef: personal data) or a body are
        // kept off; a setting that turns one back on stops the start (RequestLineLogging.ThrowIfOn, called by each host).
        RequestLineLogging.Silence(builder.Logging);
        // A null field is left out of the views and revision records (CaseJson), so a property whose C# type can be null is never required.
        builder.Services.AddOpenApi(o => o.AddSchemaTransformer((schema, ctx, ct) =>
        {
            foreach (var property in ctx.JsonTypeInfo.Properties)
                if (property.IsGetNullable) schema.Required?.Remove(property.Name);
            // An enum component is shared: a parameter default of whichever record reached it first is not the enum's default.
            if (ctx.JsonTypeInfo.Type.IsEnum) schema.Default = null;
            return Task.CompletedTask;
        }));
        builder.Services.AddCodedProblemDetails(echoRequestPath);
        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            // No outgoing HTTP client spans are recorded (no HttpClient instrumentation): a call to the platform is traced by
            // the bank only as the span that awaits it, and carries no trace context (PlatformCall).
            .WithTracing(t => t.AddAspNetCoreInstrumentation(o =>
                o.EnrichWithHttpRequest = echoRequestPath
                    ? (activity, _) => activity.SetTag("url.query", null)
                    : (activity, _) => activity.SetTag("url.path", null).SetTag("url.query", null)).AddSource(AmlTelemetry.Name))
            .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddMeter(AmlTelemetry.Name))
            .WithLogging();
        if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
    }

    /// <summary>Every exception becomes a problem: a request the server cannot take (<see cref="BadHttpRequestException"/>: a
    /// body over Api:MaxRequestBytes, one that cannot be read) with its own status and no log entry, since it is the client's,
    /// not a server error; anything else 500, logged with its exception. Then the status code pages give a body to an
    /// answer that has none.</summary>
    public static void UseProblemAnswers(this WebApplication app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = e => e is BadHttpRequestException b ? b.StatusCode : StatusCodes.Status500InternalServerError,
            // As the default, an exception an IExceptionHandler answered (CaseInputProblemHandler …) is not logged either.
            SuppressDiagnosticsCallback = c => c.Exception is BadHttpRequestException || c.ExceptionHandledBy == ExceptionHandledType.ExceptionHandlerService,
        });
        app.UseStatusCodePages();
    }
}
