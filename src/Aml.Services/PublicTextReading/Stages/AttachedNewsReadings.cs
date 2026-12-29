using System.Runtime.CompilerServices;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class AttachedNewsReadings(StageModels models, INewsModel? model = null, ArticleFactReadings? facts = null)
{
    public async IAsyncEnumerable<(string ReadingKey, Task<NewsReading> Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly? asOf, IEnumerable<EventScores> stored,
        [EnumeratorCancellation] CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var readings = Readings(requests, asOf, model is null ? null : new NewsModelMemo(model, stored, stop.Token), stop.Token);
        await using var ended = new Ended(readings, stop).ConfigureAwait(false);
        await foreach (var read in Task.WhenEach(readings).WithCancellation(ct).ConfigureAwait(false)) yield return (requests[Array.IndexOf(readings, read)].ReadingKey, read);
    }

    private sealed class Ended(Task[] readings, CancellationTokenSource stop) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(readings).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private Task<NewsReading>[] Readings(IReadOnlyList<NewsStageRequest> requests, DateOnly? asOf, NewsModelMemo? reader, CancellationToken stop)
    {
        var started = facts?.Started() ?? 0;
        var staged = requests.Where(r => !r.DigestOnly).ToList();
        var stages = staged.Zip(models.Answer([.. staged.Select(r => new PersonNews(r.Texts, r.Names))], stop)).ToDictionary(x => x.First.ReadingKey, x => x.Second, StringComparer.Ordinal);
        var allStages = Task.WhenAll(stages.Values);
        var digests = Digests(requests, asOf, reader, stop).ToList();
        var factsOf = requests.Zip(digests).SelectMany(x => x.First.Texts.Select((text, t) => (Text: text, Article: ArticleAsync(News(x.First, t, asOf), x.Second, t))))
            .GroupBy(x => x.Text, x => x.Article, StringComparer.Ordinal).ToDictionary(same => same.Key, same => FactsAsync([.. same], allStages, started, stop), StringComparer.Ordinal);
        return [.. requests.Zip(digests, (request, digest) => ReadingAsync(digest, stages.GetValueOrDefault(request.ReadingKey), [.. request.Texts.Select(text => factsOf[text])]))];
    }

    private static IEnumerable<Task<IReadOnlyList<NewsDigestReading>>> Digests(IReadOnlyList<NewsStageRequest> requests, DateOnly? asOf, NewsModelMemo? reader, CancellationToken stop)
    {
        Task before = Task.CompletedTask;
        foreach (var request in requests)
        {
            var digest = AfterAsync(before, () => [.. request.Texts.Select((_, t) => NewsDigests.ReadDigest(News(request, t, asOf), request.Names, reader))], stop);
            before = digest;
            yield return digest;
        }
    }

    private static async Task<IReadOnlyList<NewsDigestReading>> AfterAsync(Task before, Func<IReadOnlyList<NewsDigestReading>> read, CancellationToken stop)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        stop.ThrowIfCancellationRequested();
        return read();
    }

    private static NewsText News(NewsStageRequest request, int text, DateOnly? asOf) => new(request.Texts[text], request.PublishedOn?[text], asOf);

    private static async Task<ReadArticle> ArticleAsync(NewsText news, Task<IReadOnlyList<NewsDigestReading>> digests, int text)
    {
        var digest = (await digests.ConfigureAwait(false))[text];
        return new(news, digest.People, digest.Events);
    }

    private async Task<ArticleFactsReading?> FactsAsync(Task<ReadArticle>[] same, Task allStages, long started, CancellationToken stop)
    {
        if (facts is null) return null;
        await Task.WhenAll([allStages, .. same]).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var articles = await Task.WhenAll(same.Where(article => article.IsCompletedSuccessfully)).ConfigureAwait(false);
        return articles.Length == 0 ? null : (await facts.ReadAsync(articles, started, stop).ConfigureAwait(false))[0];
    }

    private static async Task<NewsReading> ReadingAsync(Task<IReadOnlyList<NewsDigestReading>> digests, Task<PersonNews>? stage, Task<ArticleFactsReading?>[] facts)
    {
        await Task.WhenAll([digests, stage ?? Task.CompletedTask, .. facts]).ConfigureAwait(false);
        var read = (await digests.ConfigureAwait(false)).Zip(await Task.WhenAll(facts).ConfigureAwait(false), (digest, found) => digest with { ArticleFacts = found });
        return new(stage is null ? null : NewsStageReading.Read(await stage.ConfigureAwait(false)), [.. read]);
    }
}
