namespace Aml.Services.PublicTextReading.Stages;

internal static class DigestsBeside
{
    internal static async Task<(TRead Read, TDigests Digests)> ReadAsync<TRead, TDigests>(Func<Task<TRead>> read, Func<CancellationToken, TDigests> digests, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reading = read();
        var digesting = Task.Run(() => digests(stop.Token), CancellationToken.None);
        try
        {
            return (await reading.ConfigureAwait(false), await digesting.ConfigureAwait(false));
        }
        catch
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await ((Task)digesting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
    }
}
