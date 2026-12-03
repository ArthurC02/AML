using Aml.Core.Ports;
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
    public static IReadOnlyList<IReadOnlyList<NewsDigest>> Digests(CaseInput input, CaseAnalysis analysis, INewsModel? model = null, DateOnly? asOf = null)
    {
        var digests = new List<IReadOnlyList<NewsDigest>>(analysis.Hits.Count);
        foreach (var hit in analysis.Hits)
        {
            var profile = hit.Profile;
            digests.Add(Of(input, profile).Select((item, i) => NewsDigests.Build(item, profile.Names, SourceRef(profile, i), model, asOf)!).ToList());
        }
        return digests;
    }

    internal static string SourceRef(SourceProfile profile, int itemIndex) => $"S{profile.Sources.Count + itemIndex + 1}";
}
