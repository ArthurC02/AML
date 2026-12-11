using Aml.Services.Jobs;

namespace Aml.Tests;

internal static class BatchServiceExtensions
{
    /// <summary>One turn of the hosted job worker: starts every due job, then drains as the worker does on shutdown.</summary>
    public static async Task<int> RunOnceAsync(this BatchService batch, CancellationToken ct)
    {
        var started = await batch.FillAsync(ct);
        await batch.DrainAsync(CancellationToken.None);
        return started;
    }
}
