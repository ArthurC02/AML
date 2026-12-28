using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class AttachedNewsReadings(INewsStageReadings readings, INewsModel? model = null)
{
    public Task<(IReadOnlyDictionary<string, NewsReading> Read, List<IReadOnlyList<NewsDigestReading>> Digests)> ReadAsync(
        List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken ct) =>
        DigestsBeside.ReadAsync(() => readings.ReadAsync(requests, asOf ?? default, ct), stop => Digests(requests, asOf, stop), ct);

    private List<IReadOnlyList<NewsDigestReading>> Digests(List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken stop)
    {
        var reader = model is null ? null : new NewsModelMemo(model, stop);
        return requests.ConvertAll(r => (IReadOnlyList<NewsDigestReading>)[.. r.Texts.Select((text, t) =>
        {
            stop.ThrowIfCancellationRequested();
            return NewsDigests.ReadDigest(new(text, r.PublishedOn?[t], asOf), r.Names, reader);
        })]);
    }
}
