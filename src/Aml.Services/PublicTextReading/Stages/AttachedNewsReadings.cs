using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Services.PublicTextReading.Stages;

/// <summary>The stage readings and the digests of attached news, read together for the platform's readText (platform-contract.md#operations).</summary>
public sealed class AttachedNewsReadings(INewsStageReadings readings, INewsModel? model = null)
{
    // The digests are read while the stage readings are awaited; a cancelled request or a failed stage reading stops them.
    public async Task<(IReadOnlyDictionary<string, NewsReading> Read, List<IReadOnlyList<NewsDigestReading>> Digests)> ReadAsync(
        List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = model is null ? null : new NewsModelMemo(model).Until(stop.Token);
        var digesting = Task.Run(() => requests.Select(r => (IReadOnlyList<NewsDigestReading>)[.. r.Texts.Select((text, t) =>
        {
            stop.Token.ThrowIfCancellationRequested();
            return NewsDigests.ReadDigest(text, r.Names, reader, r.PublishedOn?[t], asOf);
        })]).ToList(), CancellationToken.None);
        IReadOnlyDictionary<string, NewsReading> read;
        try
        {
            read = await readings.ReadAsync(requests, asOf ?? default, ct).ConfigureAwait(false);
        }
        catch
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await ((Task)digesting).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        return (read, await digesting.ConfigureAwait(false));
    }
}
