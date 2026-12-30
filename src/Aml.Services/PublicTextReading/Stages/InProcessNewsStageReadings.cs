using System.Runtime.CompilerServices;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels;

namespace Aml.Services.PublicTextReading.Stages;

public sealed class InProcessNewsStageReadings(AttachedNewsReadings readings) : INewsStageReadings
{
    public ModelInUse NewsModel { get; } = new(KnownHere: true, readings.ModelVersion);

    public async IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var (key, reading) in readings.ReadAsync(requests, asOf, [], ct).ConfigureAwait(false)) yield return (key, await reading.ConfigureAwait(false));
    }
}
