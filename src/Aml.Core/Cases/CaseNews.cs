using Aml.Core.PublicText;
using Aml.Core.Retrieval;
using Aml.Core.Subjects;

namespace Aml.Core.Cases;

public static class CaseNews
{
    public static IReadOnlyList<NewsItem> Of(CaseInput input, SourceProfile profile) =>
        PageCandidates.Find(input, profile.ProfileKey) is var (page, person) ? [PageCandidates.News(page, person)]
        : input.NewsByProfileId.GetValueOrDefault(ProfileKeys.IdOf(profile.ProfileKey)) ?? [];

    /// <param name="asOf">The analysis date: bounds a written year in a news item without a publication date.</param>
    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null, DateOnly? asOf = null) =>
        Digests(input, [.. analysis.Hits.Select(h => h.Profile)], model, asOf);

    /// <summary>As the analysis's digests, for the hits' Profiles alone (<see cref="CaseAnalyzer.HitProfiles"/>): a digest
    /// does not depend on the hit's decision.</summary>
    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, IReadOnlyList<SourceProfile> profiles, INewsModel? model = null, DateOnly? asOf = null)
    {
        var digests = new List<IReadOnlyList<NewsDigest>>(profiles.Count);
        foreach (var profile in profiles)
            digests.Add(Of(input, profile).Select((item, i) => NewsDigests.Build(item, profile.Names, SourceRef(profile, i), model, asOf)!).ToList());
        return digests;
    }

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
