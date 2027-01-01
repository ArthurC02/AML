using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static string ReadingKey(SourceProfile profile) =>
        profile.ProfileKey.IsOfDocument ? profile.ProfileKey.ToString() : profile.ProfileKey.Id.Value;

    public static string NotNamingKey(SourceProfile profile) => ReadingKey(profile) + "#not-naming";

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IReadOnlyDictionary<string, NewsReading> made) =>
        [.. CaseAnalyzer.AlertProfiles(input).Select(profile =>
        {
            var naming = input.EvidenceNewsOf(profile.ProfileKey).Select((item, at) => (Item: item, At: at, Key: ReadingKey(profile)));
            var others = input.NewsNotNaming(profile.ProfileKey).Select((item, at) => (Item: item, At: at, Key: NotNamingKey(profile)));
            return naming.Concat(others).Select((news, i) => (news.Item, Cite: Digest(profile, made.GetValueOrDefault(news.Key), news.At), Source: SourceRef(profile, i)))
                .Select(news => news.Cite(news.Item, news.Source)).ToList();
        })];

    private static Func<NewsItem, string, NewsDigest> Digest(SourceProfile profile, NewsReading? reading, int item)
    {
        if (profile.ProfileKey.IsDocumentFirm) return new NewsDigestReading([], []).Cite;
        return reading!.Unread is { } unread ? (news, source) => NewsDigest.Unread(news, source, unread) : reading.Digests![item].Cite;
    }

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
