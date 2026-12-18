using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.MatchEval;

internal sealed record PersonFacts(DateOnly? Birth, bool HanStyle, bool? Female = null);
internal sealed record FunnelPopulation(IReadOnlyList<SourceProfile> Profiles, IReadOnlyList<FunnelQuery> Queries,
    string? SourceHash = null, DateOnly? PublicationDate = null,
    IReadOnlyDictionary<string, IReadOnlyList<NewsItem>>? News = null,
    IReadOnlyDictionary<string, (string List, CandidateRow? Row)>? Attachments = null, IReadOnlyDictionary<string, PersonFacts>? Facts = null)
{
    internal DateOnly AnalysisDate => PublicationDate ?? new DateOnly(2026, 11, 26);
}
internal sealed record FunnelQuery(ScreenedSubject Subject, string Kind, bool Edge,
    IReadOnlyDictionary<string, bool?> Own);
