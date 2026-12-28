using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static IReadOnlyList<NewsItem> Of(CaseInput input, SourceProfile profile) =>
        DocumentCandidates.Find(input, profile.ProfileKey) is { } document ? [DocumentCandidates.News(document, profile.ProfileKey)]
        : input.NewsByProfileId.GetValueOrDefault(profile.ProfileKey.Id) ?? [];

    public static string ReadingKey(SourceProfile profile) =>
        profile.ProfileKey.IsOfDocument ? profile.ProfileKey.ToString() : profile.ProfileKey.Id.Value;

    public static IReadOnlyList<ProfileNews> OfAlerts(CaseInput input, IEnumerable<SourceProfile> profiles) => [.. profiles.Select(p => new ProfileNews(p, Of(input, p)))];

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(IReadOnlyList<ProfileNews> alerts, INewsModel? model, DateOnly? asOf) =>
        [.. alerts.Select(h => h.Digests((item, i) =>
            NewsDigests.Cite(item, NewsDigests.ReadDigest(new(item.Text, item.PublishedOn, asOf), h.Profile.Names, model), SourceRef(h.Profile, i))))];

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(IReadOnlyList<ProfileNews> alerts, IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>> read) =>
        [.. alerts.Select(h => h.Digests((item, i) => NewsDigests.Cite(item, read[ReadingKey(h.Profile)][i], SourceRef(h.Profile, i))))];

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}

public sealed record ProfileNews(SourceProfile Profile, IReadOnlyList<NewsItem> Items)
{
    private static readonly NewsDigestReading NotRead = new([], []);

    internal List<NewsDigest> Digests(Func<NewsItem, int, NewsDigest> digest) =>
        [.. Items.Select(Profile.ProfileKey.IsDocumentFirm ? (item, i) => NewsDigests.Cite(item, NotRead, CaseNews.SourceRef(Profile, i)) : digest)];
}
