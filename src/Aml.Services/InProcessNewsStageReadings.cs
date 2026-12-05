using Aml.Core.Screening;
using Aml.Core.Screening.Stage;

namespace Aml.Services;

/// <summary>
/// The stage readings of one analysis read here, with the configured stage readers (<see cref="NewsStageReading.Read"/>
/// per request, in order). A reader that reads asynchronously is read ahead (<see cref="StageReadAhead"/>): a first
/// reading of every request records its questions, they are awaited under the reader's one budget, and every request is
/// read again with the answers. No reader: the rules alone.
/// </summary>
/// <param name="observeStageReader">As for <see cref="CaseService"/>: wraps each stage reader of one call.</param>
/// <param name="observeStageCall">As for <see cref="CaseService"/>: wraps each awaited call of a reader read ahead.</param>
public sealed class InProcessNewsStageReadings(IEnumerable<IStageReader> stageReaders, TimeProvider clock, StageReaderObserver? observeStageReader = null,
    StageCallObserver? observeStageCall = null) : INewsStageReadings
{
    private readonly IStageReader[] stageModels = [.. stageReaders];

    /// <exception cref="ArgumentException">Two requests have the same key (CaseAnalyzer.StageReadingRequests gives distinct
    /// keys), or a request has no text; no model is asked.</exception>
    public async Task<IReadOnlyDictionary<string, NewsStageReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, CancellationToken ct)
    {
        if (requests.DistinctBy(r => r.Key, StringComparer.Ordinal).Count() != requests.Count)
            throw new ArgumentException("Two stage reading requests have the same key.", nameof(requests));
        if (requests.FirstOrDefault(r => r.Texts.Count == 0) is { } empty)
            throw new ArgumentException($"Request {empty.Key} has no text.", nameof(requests));
        var readers = await StageReadAhead.ReadersAsync(stageModels, requests.Count > 0, r => Read(requests, r), clock, observeStageReader, observeStageCall, ct)
            .ConfigureAwait(false);
        return Read(requests, readers);
    }

    private static Dictionary<string, NewsStageReading> Read(IReadOnlyList<NewsStageRequest> requests, IReadOnlyList<IStageReader> readers)
    {
        var readings = new Dictionary<string, NewsStageReading>(StringComparer.Ordinal);
        foreach (var request in requests)
            readings.Add(request.Key, NewsStageReading.Read(request.Texts, request.Names, readers)!);
        return readings;
    }
}
