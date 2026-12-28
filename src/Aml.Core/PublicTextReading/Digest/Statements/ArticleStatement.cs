using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Codes;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.Digest.NewsSummaryWords;
using static Aml.Core.SharedKernel.Phrasing;

namespace Aml.Core.PublicTextReading.Digest.Statements;

internal sealed partial class ArticleStatement(NewsDigest digest)
{
    private const int MaxDeeds = 3, MaxTold = 3;

    private static readonly NewsEventType[] WithStates = [NewsEventType.Arrest, NewsEventType.Indictment, NewsEventType.Detention, NewsEventType.Bail, NewsEventType.Conviction];
    private static readonly NewsEventType[] Outcomes = [NewsEventType.Indictment, NewsEventType.NonIndictment, NewsEventType.Conviction, NewsEventType.Acquittal];

    private readonly NewsPerson? _person = digest.People.FirstOrDefault(p => p.Match == NewsMatch.ProfileName);
    private readonly EventsByOwner _events = new(digest.Events);

    public string Gist(string title, string cite) => string.Join('\n', GistLines(title, cite));

    public string Parties() => Lines(PartyLines());

    public string Offences(string title) => Lines(OffenceLines(title));

    public string Place()
    {
        var agencies = digest.Events.Select(e => e.Agency).OfType<string>().Distinct().ToList();
        return Lines([agencies.Count > 0 ? Agencies(agencies) : NoAgencies, NoPlace, .. PointedAt(ArticleFactKind.DeedPlace, [])]);
    }

    public string Dates() => Lines([.. DateLines(), .. PointedAt(ArticleFactKind.DeedDate, [])]);

    public IReadOnlyList<string> Quotes() =>
        [.. digest.Events.OrderByDescending(e => e.IsOfThePerson).Select(e => e.Quote).Concat(ModelEvents().Concat(StatesToCheck().SelectMany(s => s)).Select(e => e.Event.Quote)).Concat(Facts.Select(f => f.Quote)).DistinctBy(q => q.TrimEnd('。'), StringComparer.Ordinal)];

    public string NamingOfThePerson()
    {
        if (_person is not null) return Names(_person.Name, _person.Mentions) + EventsTold();
        return digest.People.Where(p => p.Match == NewsMatch.ProfileSurname).Select(p => p.Name).ToList() is { Count: > 0 } forms ? SurnameOnly(forms) : NamesNobody;
    }

    public IEnumerable<string> IdentifiersOfThePerson(IReadOnlyCollection<NewsIdentifierKind> kinds) =>
        digest.People.Where(p => p.Match == NewsMatch.ProfileName).SelectMany(p => p.Identifiers).Where(i => kinds.Contains(i.Kind)).Select(i => $"{ReadingCodes.Table.Name(i.Kind)} {i.Text ?? i.Number}");

    private static string Lines(IEnumerable<string> lines) => string.Join('\n', lines.Select(Sentence));

    private IReadOnlyList<ArticleFact> Facts => digest.ArticleFacts?.Facts ?? [];

    private string EventsTold()
    {
        if (digest.Events.Count == 0) return TellsNoEvent;
        if (_events.OfThePerson.Count > 0) return TellsOfPerson;
        return _events.Unresolved.Count > 0 ? TellsOfNobodySettled : TellsOfOthers;
    }

    private IEnumerable<string> GistLines(string title, string cite)
    {
        var ofPerson = _events.OfThePerson;
        if (ofPerson.Count > 0) yield return ActorEvents(PersonOfTheList(_person?.Name), SaysAppealable() ? Phrases(ofPerson).Append(MayBeAppealed) : Phrases(ofPerson), cite);
        else yield return Titled(title) + NothingOfThePerson(cite);
        foreach (var others in ofPerson.Count > 0 ? [] : _events.OfOthers.Take(MaxTold)) yield return ActorEvents(ActorOf(others), Phrases(others), cite);
        if (Unsettled(title) is { Count: > 0 } unsettled) yield return ActorEvents(Unresolved, unsettled, cite);
        if (ofPerson.Count == 0 && _events.NotNamed.Count > 0) yield return ActorEvents(NotNamed, Phrases(_events.NotNamed), cite);
        if (Lead(title) is { } lead) yield return LeadOf(lead, cite);
        if (ReadByTheModel(ModelEvents()) is { Length: > 0 } added) yield return ByModel(added);
    }

    private static string ActorOf(IGrouping<string, NewsEvent> told) => told.First().ActorMatch == NewsMatch.ProfileSurname ? SameSurname(told.Key) : Other(told.Key);

    private string NothingOfThePerson(string cite)
    {
        if (_person is null) return PersonAbsent(cite);
        return _events.Unresolved.Count > 0 ? PersonUnsettled(_person.Label(), cite) : NothingOfPerson(_person.Label(), cite);
    }

    private List<string> Unsettled(string title)
    {
        var beside = _events.BesideThePerson(_events.Unresolved)
            .Where(e => e.Quote != title || !_events.OfThePerson.Exists(own => (own.Type, own.Certainty) == (e.Type, e.Certainty)));
        var told = Phrases(EventsByOwner.Fullest(beside).OrderByDescending(e => Outcomes.Contains(e.Type))).ToList();
        return told.Count > MaxTold ? [.. told.Take(MaxTold), More(told.Count - MaxTold)] : told;
    }

    private string? Lead(string title) =>
        digest.Events.Where(e => e.Quote.TrimEnd('。') != title).GroupBy(e => e.Quote, StringComparer.Ordinal)
            .OrderByDescending(told => told.Any(e => e.IsOfThePerson)).ThenByDescending(told => told.SelectMany(e => e.Details()).Distinct().Count())
            .Select(told => Dateline().Replace(told.Key, "")).FirstOrDefault();

    private bool SaysAppealable() => _events.OfThePerson.Exists(e => !e.Final && !NamesAnother(e) && Appealable().IsMatch(e.Quote));

    private static string ReadByTheModel(IEnumerable<(string Name, NewsModelEvent Event)> events) =>
        JoinParts(events.Select(m => $"{m.Name} {Quoted(ModelStep(m.Event), m.Event.Quote)}"));

    private static string ModelStep(NewsModelEvent told) =>
        ReadingCodes.Table.Name(told.Type) + (told.Certainty == NewsCertainty.Stated ? "" : InBrackets(ReadingCodes.Table.Name(told.Certainty)));

    private IEnumerable<(string Name, NewsModelEvent Event)> ModelEvents() =>
        digest.Events.Count > 0 ? [] : (digest.Model?.Entities ?? []).SelectMany(e => e.Events, (entity, told) => (entity.Name, told));

    private IEnumerable<List<(string Name, NewsModelEvent Event)>> StatesToCheck() =>
        (digest.Model?.Entities ?? []).Where(e => e is { ProfileName: true, Organisation: false })
            .SelectMany(e => e.Events.Where(told => told.Quote.Length > 0 && WithStates.Contains(told.Type)).GroupBy(told => told.Type, told => (e.Name, Event: told)))
            .Select(states => states.ToList()).Where(states => states.DistinctBy(s => s.Event.Certainty).Skip(1).Any());

    private IEnumerable<string> PartyLines()
    {
        var involved = digest.People.Select(p => (Person: p, Told: SumsAndSentences(_events.Of(p)))).Where(x => x.Person.Party != NewsPartyRole.Official || x.Told.Count > 0).ToList();
        var known = involved.FindAll(x => x.Person.Match == NewsMatch.ProfileName || x.Told.Count > 0 || x.Person.Roles.Count > 0);
        var none = _events.Unresolved.Count > 0 ? PartUnsettled : NoPart;
        foreach (var (person, told) in known) yield return Part(person.Label(), told.Count == 0 && person.Match == NewsMatch.ProfileName ? [none] : told);
        if (known.Count == 0) yield return NoPeople;
        if (involved.Except(known).Select(x => x.Person.Name).ToList() is { Count: > 0 } named) yield return AlsoNamed(named);
        if (_events.Unresolved.FindAll(e => e.Amount is not null) is { Count: > 0 } sums) yield return Part(Unresolved, SumsAndSentences(sums));
        if (digest.Events.Select(e => e.Quote).Distinct().SelectMany(quote => EventSlots.Gains(quote)).Distinct().ToList() is { Count: > 0 } gains) yield return GainsOf(gains);
        yield return Firms();
        foreach (var states in StatesToCheck()) yield return CheckTheOrder(ReadByTheModel(states));
    }

    private string Firms()
    {
        var employers = digest.People.SelectMany(p => p.Identifiers).Where(i => i.Kind == NewsIdentifierKind.Employer).Select(i => i.Text).OfType<string>().Distinct().ToList();
        if (employers.Count > 0) return Employers(employers);
        return (digest.Model?.Entities ?? []).Where(e => e.Organisation).Select(e => e.Name).ToList() is { Count: > 0 } firms ? FirmsByModel(firms) : NoFirms;
    }

    private IEnumerable<string> OffenceLines(string title)
    {
        var groups = ByOwner(_events.BesideThePerson).Select(g => (g.Owner, Events: g.Events.FindAll(e => e.Offences.Count > 0))).Where(g => g.Events.Count > 0).ToList();
        foreach (var (owner, events) in groups) yield return OffencesOfOwner(owner, events);
        if (groups.Count == 0) yield return NoOffences;
        var told = _events.OfThePerson.Count > 0 ? _events.OfThePerson : ByOwner(all => all).SelectMany(g => g.Events);
        var quotes = told.OrderByDescending(e => e.Offences.Count > 0).Select(e => e.Quote).Distinct(StringComparer.Ordinal).Take(MaxDeeds).ToList();
        yield return quotes.Count > 0 ? Deeds(quotes) : NoDeeds(title);
        foreach (var line in PointedAt(ArticleFactKind.DeedMethod, quotes)) yield return line;
    }

    private string OffencesOfOwner(string owner, List<NewsEvent> events)
    {
        var alone = events.FindAll(e => !NamesAnother(e));
        if (alone.Count == 0) return SharedSentence(owner, events.SelectMany(e => e.Offences).Distinct());
        var categories = alone.SelectMany(e => e.OffenceCategories).Distinct().Select(c => ReadingCodes.Table.Find("RISK_CATEGORY", c)?.Name ?? c);
        return OffencesOf(owner, alone.SelectMany(e => e.Offences).Distinct(), categories);
    }

    private IEnumerable<string> PointedAt(ArticleFactKind kind, IReadOnlyList<string> toldAbove) =>
        Facts.Where(f => f.Kind == kind).Select(f => f.Quote).Except(toldAbove).ToList() is { Count: > 0 } quotes ? [PointedAtByModel(ReadingCodes.Table.Name(kind), quotes)] : [];

    private IEnumerable<string> DateLines()
    {
        var groups = ByOwner(all => all).Select(g => (g.Owner, Dates: DatesOf(g.Events))).Where(g => g.Dates.Count > 0).ToList();
        if (groups.Count == 0) return [NoEventDates];
        var undated = _events.OfThePerson.Count > 0 && _events.OfThePerson.TrueForAll(e => e.Date is null);
        return [.. undated ? [PersonUndated] : Array.Empty<string>(), .. groups.Select(g => $"{g.Owner}：{JoinParts(g.Dates)}"), ProcedureDates];
    }

    private static List<string> DatesOf(IEnumerable<NewsEvent> events) =>
        [.. events.Where(e => e.Date is not null).GroupBy(e => e.DateValue is { } value ? Dated(value.ToString(), e.Date) : Undated(e.Date), StringComparer.Ordinal)
            .Select(g => $"{Join(g.Select(Step).Distinct())} {g.Key}")];

    private static string Step(NewsEvent told) =>
        (told.WithoutTheSentence() with { Date = null, DateValue = null, Agency = null, Amount = null, Source = NewsSource.Media }).Phrase();

    private IEnumerable<(string Owner, List<NewsEvent> Events)> ByOwner(Func<List<NewsEvent>, List<NewsEvent>> kept) =>
    [
        (PersonOfTheList(_person?.Name), _events.OfThePerson), .. _events.OfOthers.Select(o => (o.Key, o.ToList())),
        (Unresolved, kept(_events.Unresolved)), (NotNamed, kept(_events.NotNamed)),
    ];

    private bool NamesAnother(NewsEvent told) => told.Actor is not null
        && (digest.People.Any(p => p.Party != NewsPartyRole.Official && p.Name != told.Actor && told.Quote.Contains(p.Name, StringComparison.Ordinal))
            || digest.Events.Any(e => e.Quote == told.Quote && e.Actor != told.Actor && e.ActorBlank != NewsActorBlank.NotNamed && !e.IsOfTheCase));

    private IEnumerable<string> Phrases(IEnumerable<NewsEvent> events) =>
        events.Select(e => (NamesAnother(e) ? e.ByItsAgency().WithoutTheSentence() : e.ByItsAgency()).Phrase()).Distinct();

    private List<string> SumsAndSentences(IEnumerable<NewsEvent> events) => [.. events.Select(SumAndSentence).Distinct()];

    private string SumAndSentence(NewsEvent told)
    {
        var bare = told with { Date = null, DateValue = null, Agency = null, Offences = [] };
        if (!NamesAnother(told)) return bare.Phrase();
        var alone = bare.WithoutTheSentence().Phrase();
        return (told.Penalty ?? told.RequestedPenalty) is null ? alone : Quoted(alone, told.Quote);
    }

    [GeneratedRegex("(?<!不)(?:可|得|可提起)上訴")]
    private static partial Regex Appealable();

    [GeneratedRegex("^(?:〔[^〕]*〕|【[^】]*】)")]
    private static partial Regex Dateline();
}
