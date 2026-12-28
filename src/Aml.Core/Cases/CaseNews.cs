using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static string ReadingKey(SourceProfile profile) =>
        profile.ProfileKey.IsOfDocument ? profile.ProfileKey.ToString() : profile.ProfileKey.Id.Value;

    public static string NotNamingKey(SourceProfile profile) => ReadingKey(profile) + "#not-naming";

    public static Func<SourceProfile, NewsItem, int, NewsDigest> ReadIn(IReadOnlyDictionary<string, NewsReading> made) => (profile, item, i) =>
    {
        var readings = new[] { ReadingKey(profile), NotNamingKey(profile) }.Select(made.GetValueOrDefault).OfType<NewsReading>().ToList();
        return readings.Select(reading => reading.Unread).FirstOrDefault(state => state is not null) is { } unread ? NewsDigest.Unread(item, SourceRef(profile, i), unread)
            : readings.SelectMany(reading => reading.Digests ?? []).ElementAt(i).Cite(item, SourceRef(profile, i));
    };

    public static Func<SourceProfile, NewsItem, int, NewsDigest> ReadBy(INewsModel? model, DateOnly? asOf) =>
        (profile, item, i) => NewsDigests.ReadDigest(new(item.Text, item.PublishedOn, asOf), profile.Names, model).Cite(item, SourceRef(profile, i));

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IEnumerable<SourceProfile> profiles, Func<SourceProfile, NewsItem, int, NewsDigest> read) =>
        [.. profiles.Select(p => input.NewsOf(p.ProfileKey).Select((item, i) => p.ProfileKey.IsDocumentFirm ? new NewsDigestReading([], []).Cite(item, SourceRef(p, i)) : read(p, item, i)).ToList())];

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> WithFacts(IReadOnlyList<IReadOnlyList<NewsDigest>> digests, IEnumerable<ArticleFactsReading?> read)
    {
        var facts = new Queue<ArticleFactsReading?>(read);
        return [.. digests.Select(ofAlert => ofAlert.Select(digest => digest with { ArticleFacts = facts.Dequeue() }).ToList())];
    }

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
