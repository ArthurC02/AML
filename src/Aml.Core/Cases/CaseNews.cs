using Aml.Core.PublicText;
using Aml.Core.Retrieval;
using Aml.Core.Subjects;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static IReadOnlyList<NewsItem> Of(CaseInput input, SourceProfile profile) =>
        PageCandidates.Find(input, profile.ProfileKey) is { } page ? [PageCandidates.News(page, profile.ProfileKey)]
        : input.NewsByProfileId.GetValueOrDefault(ProfileKeys.IdOf(profile.ProfileKey)) ?? [];

    /// <summary>The key a Profile's news is asked for under (<see cref="Screening.NewsStageRequest.Key"/>): a list Profile's id,
    /// a page person's WEB: key.</summary>
    public static string ReadingKey(SourceProfile profile) =>
        ProfileKeys.IsWeb(profile.ProfileKey) ? profile.ProfileKey : ProfileKeys.IdOf(profile.ProfileKey);

    /// <param name="asOf">The analysis date: bounds a written year in a news item without a publication date.</param>
    /// <param name="read">The digest readings of each Profile's news by <see cref="ReadingKey"/>, read elsewhere (the platform);
    /// null: read here with <paramref name="model"/>.</param>
    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null, DateOnly? asOf = null,
        IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>>? read = null) =>
        Digests(input, [.. analysis.Hits.Select(h => h.Profile)], model, asOf, read);

    /// <summary>As the analysis's digests, for the hits' Profiles alone (<see cref="CaseAnalyzer.HitProfiles"/>): a digest
    /// does not depend on the hit's decision.</summary>
    /// <exception cref="KeyNotFoundException">With <paramref name="read"/>, a Profile with news has no digest reading (the
    /// request set left it out: a defect).</exception>
    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IReadOnlyList<SourceProfile> profiles, INewsModel? model = null, DateOnly? asOf = null,
        IReadOnlyDictionary<string, IReadOnlyList<NewsDigestReading>>? read = null)
    {
        var digests = new List<IReadOnlyList<NewsDigest>>(profiles.Count);
        foreach (var profile in profiles)
        {
            var news = Of(input, profile);
            // A firm a page's judgment names: its page is cited, not read for it (no reading is asked for a firm), on either host.
            digests.Add(ProfileKeys.IsPageFirm(profile.ProfileKey)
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
