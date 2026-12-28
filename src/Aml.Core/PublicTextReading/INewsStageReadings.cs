using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStageRequest(string ReadingKey, IReadOnlyList<string> Texts, IReadOnlyList<string> Names, IReadOnlyList<PartialDate?>? PublishedOn = null,
    bool DigestOnly = false);

public sealed record NewsReading(NewsStageReading? Stage, IReadOnlyList<NewsDigestReading>? Digests = null, UnreadNews? Unread = null)
{
    public static NewsReading NotRead(NewsStageRequest request, UnreadNews unread) => new(request.DigestOnly ? null : NewsStageReading.NotRead, Unread: unread);

    public bool IsWhole() => Unread is null && Stage?.ReasonCodes.Contains(StageVote.ReaderNoAnswer) is not true
        && Digests is { } digests && digests.All(d => d.ArticleFacts is not null);
}

public interface INewsStageReadings
{
    bool ReadsDigests => false;

    Task<IReadOnlyDictionary<string, NewsReading>> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct);
}
