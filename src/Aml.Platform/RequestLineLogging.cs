namespace Aml.Platform;

/// <summary>
/// The framework log categories that write a request's path or query, and the level they write it at. The platform keeps
/// them below that level, and refuses to start when any configured provider would log them: a caller's URL is not the
/// platform's to keep.
/// </summary>
internal static class RequestLineLogging
{
    internal static readonly (string Category, LogLevel Level)[] Categories =
    [
        ("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information), // "Request starting/finished": method, path and query
        ("Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware", LogLevel.Information), // the request line, when HTTP logging is added
        ("Microsoft.AspNetCore.Routing.Matching.DfaMatcher", LogLevel.Debug), // "candidate(s) found for the request path '…'"
        ("Microsoft.AspNetCore.Server.Kestrel.BadRequests", LogLevel.Debug), // a bad request's data, which may hold the request target
    ];

    /// <summary>Keeps each category at Warning; only a setting naming the category can lower it.</summary>
    public static void Silence(ILoggingBuilder logging)
    {
        foreach (var (category, _) in Categories) logging.AddFilter(category, LogLevel.Warning);
    }

    /// <summary>Throws when a logger of any category is enabled at its level for any provider, provider-specific settings
    /// (Logging:Console:LogLevel:…) included, as the built logger factory applies them.</summary>
    public static void ThrowIfOn(ILoggerFactory factory)
    {
        var on = Categories.Where(c => factory.CreateLogger(c.Category).IsEnabled(c.Level)).Select(c => c.Category).ToList();
        if (on.Count > 0)
            throw new InvalidOperationException("The platform logs no request path or query: set Logging:LogLevel:<category> and every provider's "
                + $"Logging:<provider>:LogLevel:<category> to Warning or above (or remove them) for {string.Join(", ", on)}.");
    }
}
