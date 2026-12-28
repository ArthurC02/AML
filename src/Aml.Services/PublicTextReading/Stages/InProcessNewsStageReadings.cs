using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class InProcessNewsStageReadings(StageModels models) : INewsStageReadings
{
    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        var staged = requests.Where(r => !r.DigestOnly).ToList();
        var answered = await models.AnswerAsync([.. staged.Select(r => new PersonNews(r.Texts, r.Names))], ct).ConfigureAwait(false);
        var stages = staged.Zip(answered).ToDictionary(x => x.First.ReadingKey, x => NewsStageReading.Read(x.Second), StringComparer.Ordinal);
        return requests.ToDictionary(r => r.ReadingKey, r => new NewsReading(stages.GetValueOrDefault(r.ReadingKey)), StringComparer.Ordinal);
    }
}
