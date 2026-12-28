using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static IReadOnlyList<NewsItem> Of(CaseInput input, SourceProfile profile) =>
        DocumentCandidates.Find(input, profile.ProfileKey) is { } document ? [DocumentCandidates.News(document)]
        : input.NewsByProfileId.GetValueOrDefault(profile.ProfileKey.Id) ?? [];

    public static string ReadingKey(SourceProfile profile) =>
        profile.ProfileKey.IsOfDocument ? profile.ProfileKey.ToString() : profile.ProfileKey.Id.Value;

    public static Func<SourceProfile, NewsItem, int, NewsDigestReading> ReadBy(INewsModel? model, DateOnly? asOf) =>
        (profile, item, _) => NewsDigests.ReadDigest(new(item.Text, item.PublishedOn, asOf), profile.Names, model);

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IEnumerable<SourceProfile> profiles, Func<SourceProfile, NewsItem, int, NewsDigestReading> read) =>
        [.. profiles.Select(p => Of(input, p).Select((item, i) => NewsDigests.Cite(item, p.ProfileKey.IsDocumentFirm ? new([], []) : read(p, item, i), SourceRef(p, i))).ToList())];

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
