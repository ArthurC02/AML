using Aml.Services.Jobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aml.Hosting.Host;

public sealed partial class JobWorker(JobDispatcher dispatcher, BatchOptions options, TimeProvider clock, ILogger<JobWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        dispatcher.Warn = message => JobWarning(log, message);
        try
        {
            await RoundsAsync(stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            // Before the database closes. A drain logged as started but never as done outlived Batch:ShutdownTimeout.
            DrainStarted(log);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            await dispatcher.DrainAsync(CancellationToken.None).ConfigureAwait(false);
            var seconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
            Drained(log, seconds);
        }
    }

    private async Task RoundsAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested) await RoundAsync(stoppingToken).ConfigureAwait(false);
    }

    private async Task RoundAsync(CancellationToken stoppingToken)
    {
        var started = 0;
        try
        {
            started = await dispatcher.FillAsync(stoppingToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a database hiccup must not stop the worker; the next round retries
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            JobTelemetry.FailedRounds.Add(1);
            RoundFailed(log, e);
        }
        if (started == 0) await Task.Delay(options.PollInterval, clock, stoppingToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Job worker stopping: waiting for running jobs")]
    private static partial void DrainStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job worker stopped: running jobs settled in {Seconds:0.0} s")]
    private static partial void Drained(ILogger logger, double seconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job worker round failed")]
    private static partial void RoundFailed(ILogger logger, Exception e);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Message}")]
    private static partial void JobWarning(ILogger logger, string message);
}
