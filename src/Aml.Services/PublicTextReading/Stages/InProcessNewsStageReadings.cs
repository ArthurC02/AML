using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Services.PublicTextReading.Stages;

/// <summary>Reads no digest: a request for digests alone gets no stage reading and asks no model.</summary>
public sealed class InProcessNewsStageReadings(IEnumerable<IStageReader> stageReaders, TimeProvider clock, StageReaderObserver? observeStageReader = null,
    StageCallObserver? observeStageCall = null) : INewsStageReadings
{
    private readonly IStageReader[] stageModels = [.. stageReaders];

    public async Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.ReadingKey, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.FirstOrDefault(r => r.Texts.Count == 0) is { } empty)
            throw new ArgumentException($"Request {empty.ReadingKey} has no text.", nameof(requests));
        var staged = requests.Where(r => !r.DigestOnly).ToList();
        var readers = await StageReadAhead.ReadersAsync(stageModels, staged.Count > 0, r => Read(staged, r), clock, observeStageReader, observeStageCall, ct)
            .ConfigureAwait(false);
        var read = Read(staged, readers);
        return requests.ToDictionary(r => r.ReadingKey, r => new NewsReading(read.GetValueOrDefault(r.ReadingKey)), StringComparer.Ordinal);
    }

    private static Dictionary<string, NewsStageReading> Read(IReadOnlyList<NewsStageRequest> requests, IReadOnlyList<IStageReader> readers)
    {
        var readings = new Dictionary<string, NewsStageReading>(StringComparer.Ordinal);
        foreach (var request in requests)
            readings.Add(request.ReadingKey, NewsStageReading.Read(request.Texts, request.Names, readers)!);
        return readings;
    }
}
