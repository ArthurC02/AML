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
            var readings = new[] { ReadingKey(profile), NotNamingKey(profile) }.Select(made.GetValueOrDefault).OfType<NewsReading>().ToList();
            return input.NewsOf(profile.ProfileKey).Select((item, i) => Digest(profile, readings, i).Invoke(item, SourceRef(profile, i))).ToList();
        })];

    private static Func<NewsItem, string, NewsDigest> Digest(SourceProfile profile, List<NewsReading> readings, int item)
    {
        if (profile.ProfileKey.IsDocumentFirm) return new NewsDigestReading([], []).Cite;
        return readings.Select(reading => reading.Unread).FirstOrDefault(state => state is not null) is { } unread ? (news, source) => NewsDigest.Unread(news, source, unread)
            : readings.SelectMany(reading => reading.Digests ?? []).ElementAt(item).Cite;
    }

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
