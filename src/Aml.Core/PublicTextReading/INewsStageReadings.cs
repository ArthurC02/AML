using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStageRequest(string ReadingKey, IReadOnlyList<string> Texts, IReadOnlyList<string> Names, IReadOnlyList<PartialDate?>? PublishedOn = null,
    bool DigestOnly = false, IReadOnlyList<DocumentId?>? Pages = null);

public sealed record NewsReading(NewsStageReading? Stage, IReadOnlyList<NewsDigestReading>? Digests = null, UnreadNews? Unread = null)
{
    public static NewsReading NotRead(NewsStageRequest request, UnreadNews unread) => new(request.DigestOnly ? null : NewsStageReading.NotRead, Unread: unread);

    public bool IsWhole() => Unread is null && Stage?.ReasonCodes.Contains(StageVote.ReaderNoAnswer) is not true
        && Digests is { } digests && digests.All(d => d.ArticleFacts is not null);

    public bool IsGivenUp() => Unread is UnreadNews.WaitOver;
}

public enum ReadTextProblem { PageNotHeld, ItemNotRead }

public interface INewsStageReadings
{
    ModelInUse NewsModel => ModelInUse.NotKnownHere;

    IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> ReadAsync(IReadOnlyList<NewsStageRequest> requests, DateOnly asOf, CancellationToken ct);
}
