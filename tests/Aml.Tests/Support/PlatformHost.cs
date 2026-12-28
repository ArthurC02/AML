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

public sealed class PlatformHost(Action<IServiceCollection>? services = null, string logLevel = "Warning", string environment = "Development",
    params (string Key, string Value)[] settings) : WebApplicationFactory<platform::Program>
{
    private readonly TestDatabase _db = new();

    public string ConnectionString => _db.ConnectionString;

    public IReadOnlyList<(string Name, string Value)> ClientHeaders { get; init; } = [];

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        foreach (var (name, value) in ClientHeaders) client.DefaultRequestHeaders.Add(name, value);
    }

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

public static class RealTimeJobWorker
{
    public static void Use(IServiceCollection s)
    {
        if (s.FirstOrDefault(d => !d.IsKeyedService && d.ImplementationType == typeof(JobWorker)) is not { } worker) return;
        s.Remove(worker);
        s.AddHostedService(sp => new JobWorker(sp.GetRequiredService<JobDispatcher>(), sp.GetRequiredService<BatchOptions>(), TimeProvider.System,
            sp.GetRequiredService<ILogger<JobWorker>>()));
    }
}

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
