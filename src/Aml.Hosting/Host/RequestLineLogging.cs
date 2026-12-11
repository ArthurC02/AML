using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Host;

/// <summary>The framework categories that write a request's path, query or body, and the lowest level they write it at: a
/// bank query holds a searched name or a subjectRef, and a caller's URL is not the platform's to keep.</summary>
public static class RequestLineLogging
{
    public static readonly IReadOnlyList<(string Category, LogLevel Level)> Categories =
    [
        // "Request starting": enabled at any level it begins the request's scope, whose RequestPath every line carries.
        ("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Critical),
        ("Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", LogLevel.Information), // the request line, when HTTP logging is added
        ("Microsoft.AspNetCore.Routing.Matching.DfaMatcher", LogLevel.Debug), // "candidate(s) found for the request path '…'"
        ("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Debug), // a bad request's data, which may hold the request target
        ("Microsoft.AspNetCore.Http.RequestDelegateFactory", LogLevel.Debug), // a body that does not bind, with the parser's message
    ];

    private static LogLevel Floor(LogLevel level) => level >= LogLevel.Warning ? LogLevel.None : LogLevel.Warning;

    // The Windows event log has a rule of its own (WebApplication.CreateBuilder), which outranks a rule for every provider.
    private const string EventLog = "Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider";

    /// <summary>Only a provider's own setting can lower it, and <see cref="ThrowIfOn"/> then stops the start.</summary>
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
