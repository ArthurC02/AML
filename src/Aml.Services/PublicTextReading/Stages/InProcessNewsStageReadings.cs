using System.Runtime.CompilerServices;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class InProcessNewsStageReadings(StageModels models) : INewsStageReadings
{
    public async IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, [EnumeratorCancellation] CancellationToken ct)
    {
        var answered = await Task.WhenAll(models.Answer([.. requests.Select(r => new PersonNews(r.Texts, r.Names))], ct)).ConfigureAwait(false);
        foreach (var (request, news) in requests.Zip(answered)) yield return (request.ReadingKey, new(NewsStageReading.Read(news)));
    }
}
