using Aml.Services.Jobs;

namespace Aml.Tests;

internal static class JobDispatcherExtensions
{
    /// <summary>One turn of the hosted job worker: starts every due job, then drains as the worker does on shutdown.</summary>
    public static async Task<int> RunOnceAsync(this JobDispatcher dispatcher, CancellationToken ct)
    {
        var started = await dispatcher.FillAsync(ct);
        await dispatcher.DrainAsync(CancellationToken.None);
        return started;
    }
}
