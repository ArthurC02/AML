using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading;

/// <summary>Nothing else of the Profile and nothing of the customer or the Case.</summary>
/// <param name="ReadingKey">The key its reading is answered under: a list Profile's id, a page person's Profile key, or on the platform the item's position.</param>
/// <param name="DigestOnly">The digests are wanted but no stage reading, so no stage model is asked for these texts.</param>
public sealed record NewsStageRequest(string ReadingKey, IReadOnlyList<string> Texts, IReadOnlyList<string> Names, IReadOnlyList<PartialDate?>? PublishedOn = null,
    bool DigestOnly = false);

/// <summary>Digests null from a port that does not read them.</summary>
public sealed record NewsReading(NewsStageReading? Stage, IReadOnlyList<NewsDigestReading>? Digests = null);

/// <summary>One call an analysis, so one time budget is spent across its requests in order (platform-contract.md#operations).</summary>
public interface INewsStageReadings
{
    /// <summary>False (the in-process readings): the Case builds the digests itself.</summary>
    bool ReadsDigests => false;

    /// <param name="asOf">A digest reads it: it bounds a written year of an undated item.</param>
    Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct);
}
