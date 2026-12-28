using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.Cases.Report;

internal sealed partial class ToldNews(NewsDigest digest)
{
    private static readonly NewsEventType[] WithStates = [NewsEventType.Arrest, NewsEventType.Indictment, NewsEventType.Detention, NewsEventType.Bail, NewsEventType.Conviction];

    public NewsDigest Digest => digest;

    public NewsPerson? Person { get; } = digest.People.FirstOrDefault(p => p.Match == NewsMatch.ProfileName);

    public List<NewsEvent> OfPerson { get; } = Fullest(digest.Events.Where(e => e.ActorMatch == NewsMatch.ProfileName));

    public List<IGrouping<string, NewsEvent>> OfOthers { get; } =
        [.. Fullest(digest.Events.Where(e => e.Actor is not null && e.ActorMatch != NewsMatch.ProfileName)).GroupBy(e => e.Actor!, StringComparer.Ordinal)];

    public List<NewsEvent> OfNobody(NewsActorBlank blank) => [.. digest.Events.Where(e => e.ActorBlank == blank).DistinctBy(e => (e.Type, e.Certainty, e.Quote))];

    public List<NewsEvent> BesideThePerson(NewsActorBlank blank) => OfNobody(blank).FindAll(e => !OfPerson.Exists(own => own.Quote == e.Quote));

    public IEnumerable<(string Owner, List<NewsEvent> Events)> ByOwner(Func<NewsActorBlank, List<NewsEvent>> nobody) =>
    [
        (NewsAnswerWords.PersonOfTheList(Person?.Name), OfPerson), .. OfOthers.Select(o => (o.Key, o.ToList())),
        (NewsSummaryWords.Unresolved, nobody(NewsActorBlank.Unresolved)), (NewsSummaryWords.NotNamed, nobody(NewsActorBlank.NotNamed)),
    ];

    public List<string> Quotes() =>
        [.. digest.Events.OrderByDescending(e => e.ActorMatch == NewsMatch.ProfileName).Select(e => e.Quote).Concat(ModelEvents().Concat(StatesToCheck().SelectMany(s => s)).Select(e => e.Event.Quote)).Concat(PointedAt.Select(f => f.Quote)).DistinctBy(q => q.TrimEnd('。'), StringComparer.Ordinal)];

    public IReadOnlyList<ArticleFact> PointedAt => digest.ArticleFacts?.Facts ?? [];

    public IEnumerable<(string Name, NewsModelEvent Event)> ModelEvents() =>
        digest.Events.Count > 0 ? [] : (digest.Model?.Entities ?? []).SelectMany(e => e.Events, (entity, told) => (entity.Name, told));

    public IEnumerable<List<(string Name, NewsModelEvent Event)>> StatesToCheck() =>
        (digest.Model?.Entities ?? []).Where(e => e is { ProfileName: true, Organisation: false })
            .SelectMany(e => e.Events.Where(told => told.Quote.Length > 0 && WithStates.Contains(told.Type)).GroupBy(told => told.Type, told => (e.Name, Event: told)))
            .Select(states => states.ToList()).Where(states => states.DistinctBy(s => s.Event.Certainty).Skip(1).Any());

    public bool NamesAnother(NewsEvent told) => told.Actor is not null && SharesItsSentence(told);

    private bool SharesItsSentence(NewsEvent told) =>
        digest.People.Any(p => p.Party != NewsPartyRole.Official && !IsActor(p, told) && told.Quote.Contains(p.Name, StringComparison.Ordinal))
        || digest.Events.Any(e => e.Quote == told.Quote && e.Actor != told.Actor && e.ActorBlank != NewsActorBlank.NotNamed && !IsOfTheCase(e));

    private static bool IsOfTheCase(NewsEvent e) => e.ActorBlank is not null && e.Type is NewsEventType.Investigation or NewsEventType.Search;

    public IEnumerable<string> Phrases(IEnumerable<NewsEvent> events) =>
        events.Select(ByItsAgency).Select(e => (NamesAnother(e) ? WithoutTheSentence(e) : e).Phrase()).Distinct();

    public string? Lead(string title) =>
        digest.Events.Where(e => e.Quote.TrimEnd('。') != title).GroupBy(e => e.Quote, StringComparer.Ordinal)
            .OrderByDescending(told => told.Any(e => e.ActorMatch == NewsMatch.ProfileName)).ThenByDescending(told => told.SelectMany(Details).Distinct().Count())
            .Select(told => Dateline().Replace(told.Key, "")).FirstOrDefault();

    public List<string> Gains() => [.. digest.Events.Select(e => e.Quote).Distinct().SelectMany(quote => EventSlots.Gains(quote)).Distinct()];

    public static NewsEvent ByItsAgency(NewsEvent told)
    {
        var (prosecutors, court) = (told.Agency?.Contains('檢') == true, told.Agency?.Contains('院') == true);
        var acted = told.Type switch
        {
            NewsEventType.Indictment or NewsEventType.NonIndictment => prosecutors,
            NewsEventType.Conviction or NewsEventType.Acquittal => court && !prosecutors,
            NewsEventType.RegulatoryPenalty => !court && !prosecutors,
            _ => false,
        };
        return acted ? told : told with { Agency = null };
    }

    public IEnumerable<string> SumsAndSentences(IEnumerable<NewsEvent> events) => events.Select(SumAndSentence).Distinct();

    private string SumAndSentence(NewsEvent told)
    {
        var bare = told with { Date = null, DateValue = null, Agency = null, Offences = [] };
        if (!NamesAnother(told)) return bare.Phrase();
        var alone = WithoutTheSentence(bare).Phrase();
        return (told.Penalty ?? told.RequestedPenalty) is null ? alone : NewsSummaryWords.Quoted(alone, told.Quote);
    }

    public bool SaysAppealable() => OfPerson.Exists(e => !e.Final && !NamesAnother(e) && Appealable().IsMatch(e.Quote));

    public static string Step(NewsEvent told) =>
        (WithoutTheSentence(told) with { Date = null, DateValue = null, Agency = null, Amount = null, Source = NewsSource.Media }).Phrase();

    private static bool IsActor(NewsPerson person, NewsEvent told) => person.Name == told.Actor;

    private static NewsEvent WithoutTheSentence(NewsEvent told) => told with { Offences = [], Penalty = null, RequestedPenalty = null, Final = false };

    public static List<NewsEvent> Fullest(IEnumerable<NewsEvent> events)
    {
        var told = events.ToList();
        var kept = told.Where((e, i) => !told.Where((other, j) => j != i && Covers(other, e) && (j < i || !Covers(e, other))).Any()).ToList();
        return kept.TrueForAll(e => e.DateValue is not null) ? [.. kept.OrderBy(e => e.DateValue!.Value.LatestDay)] : kept;
    }

    private static bool Covers(NewsEvent wide, NewsEvent narrow) =>
        (wide.Type, wide.Certainty, wide.Actor) == (narrow.Type, narrow.Certainty, narrow.Actor) && Details(narrow).IsSubsetOf(Details(wide));

    private static HashSet<string> Details(NewsEvent e) =>
        [.. new[] { e.DateValue?.ToString() ?? e.Date, e.Agency, e.Amount, e.Penalty, e.RequestedPenalty }.OfType<string>(), .. e.Offences, .. e.Final ? new[] { NewsSummaryWords.Final } : []];

    [GeneratedRegex("(?<!不)(?:可|得|可提起)上訴")]
    private static partial Regex Appealable();

    [GeneratedRegex("^(?:〔[^〕]*〕|【[^】]*】)")]
    private static partial Regex Dateline();
}
