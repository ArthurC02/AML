using Aml.Core.PublicText;
using Aml.Core.Shared;

namespace Aml.Core.Screening;

/// <summary>
/// One Profile's attached news to be read into its stage reading (<see cref="NewsStageReading.Read"/>) and, by a port that
/// reads them (<see cref="INewsStageReadings.ReadsDigests"/>), its digests (<see cref="NewsDigests.ReadDigest"/>): the texts
/// in file order, the Profile's names and each text's publication date, nothing else of the Profile and nothing of the
/// customer or the Case.
/// </summary>
/// <param name="Key">The Profile id (a page person's WEB: key), to match the reading back.</param>
/// <param name="PublishedOn">Each text's publication date, in the texts' order (null where it has none); read by the digests
/// alone. Null: none has one.</param>
/// <param name="DigestOnly">True: the Profile's digests are wanted but no stage reading (no ADVERSE_MEDIA condition takes it):
/// its texts are not read for their stage, so no stage model is asked for them.</param>
public sealed record NewsStageRequest(string Key, IReadOnlyList<string> Texts, IReadOnlyList<string> Names, IReadOnlyList<PartialDate?>? PublishedOn = null,
    bool DigestOnly = false);

/// <summary>What one request gives back: its stage reading (null for a <see cref="NewsStageRequest.DigestOnly"/> request) and,
/// from a port that reads them, the digest reading of each text in the texts' order (null from one that does not).</summary>
public sealed record NewsReading(NewsStageReading? Stage, IReadOnlyList<NewsDigestReading>? Digests = null);

/// <summary>
/// Where a Case's analysis takes the stage readings of its attached news (platform-contract.md, watchlist-and-adverse-information.md#three-readers):
/// all requests of one analysis in one call (Cases.CaseAnalyzer.StageReadingRequests), awaited before the pure analysis. In
/// one call, a reader with one time budget for an analysis (the language model) spends it across all the requests, and the
/// questions are asked in the requests' order; an implementation over a network may answer the requests independently.
/// A port that also reads the digests (the platform's) is given every hit Profile with news (Cases.CaseAnalyzer.NewsReadingRequests),
/// and the Case then builds no digest itself.
/// </summary>
public interface INewsStageReadings
{
    /// <summary>True: <see cref="ReadAsync"/> also reads each request's digests, with the news model where the texts are read.
    /// False (the default, the in-process readings): the Case builds the digests itself.</summary>
    bool ReadsDigests => false;

    /// <summary>The reading of each request, by its <see cref="NewsStageRequest.Key"/>; a cancelled <paramref name="ct"/> throws.</summary>
    /// <param name="asOf">The analysis date, which a digest reads (it bounds a written year of an undated item).</param>
    Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct);
}
