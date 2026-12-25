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

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null, DateOnly? asOf = null,
        IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>>? read = null) =>
        Digests(input, [.. analysis.Hits.Select(h => h.Profile)], model, asOf, read);

    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IReadOnlyList<SourceProfile> profiles, INewsModel? model = null, DateOnly? asOf = null,
        IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>>? read = null)
    {
        var digests = new List<IReadOnlyList<NewsDigest>>(profiles.Count);
        foreach (var profile in profiles)
        {
            var news = Of(input, profile);
            digests.Add(profile.ProfileKey.IsDocumentFirm
                ? news.Select((item, i) => NewsDigests.Cite(item, NotRead, SourceRef(profile, i))).ToList()
                : read is null || news.Count == 0
                ? news.Select((item, i) => NewsDigests.Build(item, profile.Names, SourceRef(profile, i), model, asOf)!).ToList()
                : news.Select((item, i) => NewsDigests.Cite(item, read[ReadingKey(profile)][i], SourceRef(profile, i))).ToList());
        }
        return digests;
    }

    private static readonly NewsDigestReading NotRead = new([], []);

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
