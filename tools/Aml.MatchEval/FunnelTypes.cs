using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal sealed record GeneratedPerson(bool Female, string Country, string DocType, string DocNumber, string DocCountry);
internal sealed record PersonFacts(DateOnly? Birth, bool HanStyle, DateOnly? ProfileBirth = null, GeneratedPerson? Person = null);
internal sealed record FunnelPopulation(IReadOnlyList<SourceProfile> Profiles, IReadOnlyList<FunnelQuery> Queries,
    string? SourceHash = null, DateOnly? PublicationDate = null,
    IReadOnlyDictionary<string, IReadOnlyList<NewsItem>>? News = null,
    IReadOnlyDictionary<string, (string List, CandidateRow? Row)>? Attachments = null, IReadOnlyDictionary<string, PersonFacts>? Facts = null);
internal sealed record FunnelQuery(ScreenedSubject Subject, string Kind, string List, bool Edge,
    IReadOnlyDictionary<string, bool?> Own, bool HanStyle = false);
internal sealed record FunnelHit(string Key, bool? Same, decimal Score, string Decision, bool BirthOnly, int Membership);
internal sealed record FunnelCut(decimal? Match, decimal? NoMatch);
