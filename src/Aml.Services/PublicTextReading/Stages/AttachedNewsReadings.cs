using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class AttachedNewsReadings(INewsStageReadings readings, INewsModel? model = null, ArticleFactReadings? facts = null)
{
    public async Task<(IReadOnlyDictionary<string, NewsReading> Read, List<IReadOnlyList<NewsDigestReading>> Digests)> ReadAsync(
        List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken ct)
    {
        var started = facts?.Started() ?? 0;
        var (read, digests) = await DigestsBeside.ReadAsync(() => readings.ReadAsync(requests, asOf ?? default, ct), stop => Digests(requests, asOf, stop), ct).ConfigureAwait(false);
        if (facts is null) return (read, digests);
        var articles = requests.Zip(digests).SelectMany(x => x.Second.Select((digest, t) => new ReadArticle(News(x.First, t, asOf), digest.People, digest.Events))).ToList();
        var kept = new Queue<ArticleFactsReading?>(await facts.ReadAsync(articles, started, ct).ConfigureAwait(false));
        return (read, digests.ConvertAll(ofItem => (IReadOnlyList<NewsDigestReading>)[.. ofItem.Select(digest => digest with { ArticleFacts = kept.Dequeue() })]));
    }

    private List<IReadOnlyList<NewsDigestReading>> Digests(List<NewsStageRequest> requests, DateOnly? asOf, CancellationToken stop)
    {
        var reader = model is null ? null : new NewsModelMemo(model, stop);
        return requests.ConvertAll(r => (IReadOnlyList<NewsDigestReading>)[.. r.Texts.Select((_, t) =>
        {
            stop.ThrowIfCancellationRequested();
            return NewsDigests.ReadDigest(News(r, t, asOf), r.Names, reader);
        })]);
    }

    private static NewsText News(NewsStageRequest request, int text, DateOnly? asOf) => new(request.Texts[text], request.PublishedOn?[text], asOf);
}
