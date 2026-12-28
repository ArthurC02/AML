using Aml.Infra.Platform;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Host;

public static partial class RequestLineLogging
{
    public static string? RequestId(HttpRequest request) =>
        request.Headers.TryGetValue(PlatformRequestIds.Header, out var values) && values is [var id] && PlatformRequestIds.IsWellFormed(id) ? id : null;

    public const string CallerTag = "aml.platform.caller";

    public static void UseRequestLine(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RequestLineLogging).FullName!);
        app.Use(async (context, next) =>
        {
            var operation = context.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
            try
            {
                await next(context).ConfigureAwait(false);
            }
            finally
            {
                WriteLine(logger, operation, context);
            }
        });
    }

    private static void WriteLine(ILogger logger, string? operation, HttpContext context)
    {
        if (!logger.IsEnabled(LogLevel.Information)) return;
        var (caller, requestId, use) = (context.Request.Caller(), RequestId(context.Request), RequestUse.Of(context));
        Served(logger, operation, context.Response.StatusCode, caller, requestId, use.Caller, use.Units);
    }

    public static FetchEnded FetchLine(ILoggerFactory loggers)
    {
        var logger = loggers.CreateLogger(typeof(RequestLineLogging).FullName!);
        return (order, outcome) => Fetched(logger, "fetchPage", outcome, order.Asker?.RequestId, order.Asker?.Caller, 1);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Request {Operation}: status {Status}, caller {Caller}, request id {RequestId}, name {CallerName}, units {Units}")]
    private static partial void Served(ILogger logger, string? operation, int status, string? caller, string? requestId, string? callerName, int? units);

    [LoggerMessage(Level = LogLevel.Information, Message = "Work {Operation}: outcome {Outcome}, request id {RequestId}, name {CallerName}, units {Units}")]
    private static partial void Fetched(ILogger logger, string operation, string outcome, string? requestId, string? callerName, int units);

    public static readonly IReadOnlyList<(string Category, LogLevel Level)> Categories =
    [
        ("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Critical),
        ("Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", LogLevel.Information),
        ("Microsoft.AspNetCore.Routing.Matching.DfaMatcher", LogLevel.Debug),
        ("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Debug),
        ("Microsoft.AspNetCore.Http.RequestDelegateFactory", LogLevel.Debug),
    ];

    private static LogLevel Floor(LogLevel level) => level >= LogLevel.Warning ? LogLevel.None : LogLevel.Warning;

    private const string EventLog = "Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider";

    public static void Silence(ILoggingBuilder logging)
    {
        foreach (var (category, level) in Categories) logging.AddFilter(category, Floor(level));
        logging.Services.Configure<LoggerFilterOptions>(o =>
        {
            foreach (var (category, level) in Categories) o.Rules.Add(new LoggerFilterRule(EventLog, category, Floor(level), null));
        });
    }

    public static void ThrowIfOn(ILoggerFactory factory)
    {
        var on = Categories.Where(c => factory.CreateLogger(c.Category).IsEnabled(c.Level)).Select(c => c.Category).ToList();
        if (on.Count > 0)
            throw new InvalidOperationException("This host logs no request path, query or body: set Logging:LogLevel:<category> and every provider's "
                + $"Logging:<provider>:LogLevel:<category> to None for Microsoft.AspNetCore.Hosting.Diagnostics and to Warning or above for the others "
                + $"(or remove them); on now: {string.Join(", ", on)}.");
    }
}
