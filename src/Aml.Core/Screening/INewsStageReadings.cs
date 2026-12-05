namespace Aml.Core.Screening;

/// <summary>
/// One Profile's attached news to be read into its stage reading (<see cref="NewsStageReading.Read"/>): the texts in file
/// order and the Profile's names, nothing else of the Profile and nothing of the customer or the Case.
/// </summary>
/// <param name="Key">The Profile id, to match the reading back.</param>
public sealed record NewsStageRequest(string Key, IReadOnlyList<string> Texts, IReadOnlyList<string> Names);

/// <summary>
/// Where a Case's analysis takes the stage readings of its attached news (platform-contract.md, watchlist-and-adverse-information.md#three-readers):
/// all requests of one analysis in one call (Cases.CaseAnalyzer.StageReadingRequests), awaited before the pure analysis. In
/// one call, a reader with one time budget for an analysis (the language model) spends it across all the requests, and the
/// questions are asked in the requests' order; an implementation over a network may answer the requests independently.
/// </summary>
public interface INewsStageReadings
{
    /// <summary>The reading of each request, by its <see cref="NewsStageRequest.Key"/>; a cancelled <paramref name="ct"/> throws.</summary>
    Task<IReadOnlyDictionary<string, NewsStageReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, CancellationToken ct);
}
