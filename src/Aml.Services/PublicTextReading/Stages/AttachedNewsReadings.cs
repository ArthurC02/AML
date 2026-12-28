using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class AttachedNewsReadings(INewsStageReadings readings, INewsModel? model = null)
{
    public async Task<(IReadOnlyDictionary<string, NewsReading> Read, List<IReadOnlyList<NewsDigestReading>> Digests)> ReadAsync(
        List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reader = model is null ? null : new NewsModelMemo(model).Until(stop.Token);
        var digesting = Task.Run(() => requests.Select(r => (IReadOnlyList<NewsDigestReading>)[.. r.Texts.Select((text, t) =>
        {
            stop.Token.ThrowIfCancellationRequested();
            return NewsDigests.ReadDigest(new(text, r.PublishedOn?[t], asOf), r.Names, reader);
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
