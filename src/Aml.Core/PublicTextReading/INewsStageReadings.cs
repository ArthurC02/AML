using Aml.Core.PublicTextReading.Digest;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStageRequest(string ReadingKey, IReadOnlyList<string> Texts, IReadOnlyList<string> Names, IReadOnlyList<PartialDate?>? PublishedOn = null,
    bool DigestOnly = false);

public sealed record NewsReading(NewsStageReading? Stage, IReadOnlyList<NewsDigestReading>? Digests = null);

public interface INewsStageReadings
{
    bool ReadsDigests => false;

    Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct);
}
