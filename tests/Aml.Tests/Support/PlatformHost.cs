extern alias platform;

using System.Collections.Concurrent;
using Aml.Hosting.Host;
using Aml.Services.Jobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aml.Tests;

/// <summary>The public-data platform's host (src/Aml.Platform) on its own database, its job worker polling every 20 ms, with
/// the services a test gives; warnings only are logged unless it says otherwise.</summary>
public sealed class PlatformHost(Action<IServiceCollection>? services = null, string logLevel = "Warning", string environment = "Development",
    params (string Key, string Value)[] settings) : WebApplicationFactory<platform::Program>
{
    private readonly TestDatabase _db = new();

    public string ConnectionString => _db.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Database:ConnectionString", _db.ConnectionString);
        builder.UseSetting("Batch:PollInterval", "00:00:00.020");
        builder.UseSetting("Logging:LogLevel:Default", logLevel);
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        if (services is not null) builder.ConfigureTestServices(services);
        builder.ConfigureTestServices(RealTimeJobWorker.Use);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _db.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _db.Dispose();
    }
}

/// <summary>The worker waits on the host's TimeProvider; a test that gives a host a manual clock steps it for the waits it
/// measures only, so the test hosts' 20 ms poll stays on real time.</summary>
public static class RealTimeJobWorker
{
    public static void Use(IServiceCollection s)
    {
        // A role of the platform has no worker, and gets none here.
        if (s.FirstOrDefault(d => !d.IsKeyedService && d.ImplementationType == typeof(JobWorker)) is not { } worker) return;
        s.Remove(worker);
        s.AddHostedService(sp => new JobWorker(sp.GetRequiredService<JobDispatcher>(), sp.GetRequiredService<BatchOptions>(), TimeProvider.System,
            sp.GetRequiredService<ILogger<JobWorker>>()));
    }
}

/// <summary>Every log entry at any level: its level, its message, its fields and its exception.</summary>
internal sealed class EveryLog : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Entries { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.Select(f => $"{f.Key}={f.Value}") ?? [];
        Entries.Enqueue($"{logLevel} | {formatter(state, exception)} | {string.Join(" | ", fields)} | {exception}");
    }
    public void Dispose() { }
}
