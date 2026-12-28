using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.Cases.Explanation.SummarySentences;
using static Aml.Core.Cases.Report.NewsAnswerWords;

namespace Aml.Core.Cases.Report;

internal static class NewsAnswers
{
    private const int MaxDeeds = 3, MaxTold = 3;

    private static readonly NewsEventType[] Outcomes = [NewsEventType.Indictment, NewsEventType.NonIndictment, NewsEventType.Conviction, NewsEventType.Acquittal];

    public static IEnumerable<ReviewBlock> Of(AlertExplanation alert) => alert.NewsDigests.Select((digest, i) => Block(i + 1, CitedSource.Of(alert, digest), new(digest)));

    private static ReviewBlock Block(int number, CitedSource source, ToldNews news)
    {
        var firm = source.Alert.ProfileKey.IsDocumentFirm;
        var untold = firm ? FirmNotRead : NewsNotRead(news.Digest.NotRead);
        return new(NewsAnswerWords.Block(number), "1B",
        [
            new("P10", Medium, source.Medium()),
            new("P11", PublishedOn, source.Source.PublishedOn is { } date ? Published(date) : NoPublicationDate),
            new("P12", Gist, untold is null ? string.Join('\n', CoreOf(source, news)) : TitleOf(source) + Sentence(untold)),
            new("P13", Parties, firm ? FirmOfTheList(source.Alert.ProfileName) : untold ?? Lines(PartiesOf(news))),
            new("P14", Offences, untold ?? Lines(OffencesOf(source, news))),
            new("P15", Place, untold ?? Lines([AgenciesOf(news), NoPlace, .. PointedAt(news, ArticleFactKind.DeedPlace, [])])),
            new("P16", Happened, untold ?? Lines([.. DatesOf(news), .. PointedAt(news, ArticleFactKind.DeedDate, [])])),
        ]);
    }

    private static string Lines(IEnumerable<string> lines) => string.Join('\n', lines.Select(Sentence));

    private static string TitleOf(CitedSource source) => source.Title.Length > 0 ? Titled(source.Title) : "";

    private static IEnumerable<string> CoreOf(CitedSource source, ToldNews news)
    {
        if (news.OfPerson.Count > 0) yield return NewsSummaryWords.ActorEvents(PersonOfTheList(news.Person?.Name), OwnEvents(news), source.Cite);
        else yield return TitleOf(source) + Nothing(source, news);
        foreach (var others in news.OfPerson.Count > 0 ? [] : news.OfOthers.Take(MaxTold)) yield return NewsSummaryWords.ActorEvents(Actor(others), news.Phrases(others), source.Cite);
        if (Unsettled(news, source.Title) is { Count: > 0 } unsettled) yield return NewsSummaryWords.ActorEvents(NewsSummaryWords.Unresolved, unsettled, source.Cite);
        if (news.OfPerson.Count == 0 && news.OfNobody(NewsActorBlank.NotNamed) is { Count: > 0 } unnamed) yield return NewsSummaryWords.ActorEvents(NewsSummaryWords.NotNamed, news.Phrases(unnamed), source.Cite);
        if (news.Lead(source.Title) is { } lead) yield return LeadOf(lead, source.Cite);
        if (Model(news.ModelEvents()) is { Length: > 0 } added) yield return ByModel(added);
    }

    private static IEnumerable<string> OwnEvents(ToldNews news) => news.SaysAppealable() ? [.. news.Phrases(news.OfPerson), Appealable] : news.Phrases(news.OfPerson);

    private static string Actor(IGrouping<string, NewsEvent> told) => told.First().ActorMatch == NewsMatch.ProfileSurname ? SameSurname(told.Key) : Other(told.Key);

    private static string Nothing(CitedSource source, ToldNews news)
    {
        if (news.Person is not { } person) return PersonAbsent(source.Cite);
        return news.OfNobody(NewsActorBlank.Unresolved).Count > 0 ? PersonUnsettled(person.Label(), source.Cite) : NothingOfPerson(person.Label(), source.Cite);
    }

    private static List<string> Unsettled(ToldNews news, string title)
    {
        var beside = news.BesideThePerson(NewsActorBlank.Unresolved).Where(e => e.Quote != title || !news.OfPerson.Exists(own => (own.Type, own.Certainty) == (e.Type, e.Certainty)));
        var told = news.Phrases(ToldNews.Fullest(beside).OrderByDescending(e => Outcomes.Contains(e.Type))).ToList();
        return told.Count > MaxTold ? [.. told.Take(MaxTold), More(told.Count - MaxTold)] : told;
    }

    private static string Model(IEnumerable<(string Name, NewsModelEvent Event)> events) =>
        JoinParts(events.Select(m => OfActor(m.Name, NewsSummaryWords.Quoted(
            ModelStep(CodeCatalog.Name(m.Event.Type), m.Event.Certainty == NewsCertainty.Stated ? null : CodeCatalog.Name(m.Event.Certainty)), m.Event.Quote))));

    private static IEnumerable<string> PartiesOf(ToldNews news)
    {
        var involved = news.Digest.People.Select(p => (Person: p, Told: news.SumsAndSentences(EventsOf(news, p)).ToList())).Where(x => x.Person.Party != NewsPartyRole.Official || x.Told.Count > 0).ToList();
        var known = involved.FindAll(x => x.Person.Match == NewsMatch.ProfileName || x.Told.Count > 0 || x.Person.Roles.Count > 0);
        var none = news.OfNobody(NewsActorBlank.Unresolved).Count > 0 ? PartUnsettled : NoPart;
        foreach (var (person, told) in known) yield return Part(person.Label(), told.Count == 0 && person.Match == NewsMatch.ProfileName ? [none] : told);
        if (known.Count == 0) yield return NoPeople;
        if (involved.Except(known).Select(x => x.Person.Name).ToList() is { Count: > 0 } named) yield return AlsoNamed(named);
        if (news.OfNobody(NewsActorBlank.Unresolved).FindAll(e => e.Amount is not null) is { Count: > 0 } sums) yield return Part(NewsSummaryWords.Unresolved, news.SumsAndSentences(sums));
        if (news.Gains() is { Count: > 0 } gains) yield return GainsOf(gains);
        yield return FirmsOf(news.Digest);
        foreach (var states in news.StatesToCheck()) yield return CheckTheOrder(Model(states));
    }

    private static List<NewsEvent> EventsOf(ToldNews news, NewsPerson person) =>
        person.Match == NewsMatch.ProfileName ? news.OfPerson : [.. news.OfOthers.Where(o => o.Key == person.Name).SelectMany(o => o)];

    private static string FirmsOf(NewsDigest digest)
    {
        var employers = digest.People.SelectMany(p => p.Identifiers).Where(i => i.Kind == NewsIdentifierKind.Employer).Select(i => i.Text).OfType<string>().Distinct().ToList();
        if (employers.Count > 0) return Employers(employers);
        return (digest.Model?.Entities ?? []).Where(e => e.Organisation).Select(e => e.Name).ToList() is { Count: > 0 } firms ? FirmsByModel(firms) : NoFirms;
    }

    private static IEnumerable<string> OffencesOf(CitedSource source, ToldNews news)
    {
        var groups = news.ByOwner(news.BesideThePerson).Select(g => (g.Owner, Events: g.Events.FindAll(e => e.Offences.Count > 0))).Where(g => g.Events.Count > 0).ToList();
        foreach (var (owner, events) in groups) yield return OffencesOf(owner, events, news);
        if (groups.Count == 0) yield return NoOffences;
        var told = news.OfPerson.Count > 0 ? news.OfPerson : news.ByOwner(news.OfNobody).SelectMany(g => g.Events);
        var quotes = told.OrderByDescending(e => e.Offences.Count > 0).Select(e => e.Quote).Distinct(StringComparer.Ordinal).Take(MaxDeeds).ToList();
        yield return quotes.Count > 0 ? Deeds(quotes) : NoDeeds(source.Title);
        foreach (var line in PointedAt(news, ArticleFactKind.DeedMethod, quotes)) yield return line;
    }

    private static string OffencesOf(string owner, List<NewsEvent> events, ToldNews news)
    {
        var alone = events.FindAll(e => !news.NamesAnother(e));
        if (alone.Count == 0) return SharedSentence(owner, events.SelectMany(e => e.Offences).Distinct());
        var categories = alone.SelectMany(e => e.OffenceCategories).Distinct().Select(c => CodeCatalog.Find("RISK_CATEGORY", c)?.Name ?? c);
        return NewsAnswerWords.OffencesOf(owner, alone.SelectMany(e => e.Offences).Distinct(), categories);
    }

    private static IEnumerable<string> PointedAt(ToldNews news, ArticleFactKind kind, IReadOnlyList<string> toldAbove) =>
        news.PointedAt.Where(f => f.Kind == kind).Select(f => f.Quote).Except(toldAbove).ToList() is { Count: > 0 } quotes ? [PointedAtByModel(CodeCatalog.Name(kind), quotes)] : [];

    private static string AgenciesOf(ToldNews news) =>
        news.Digest.Events.Select(e => e.Agency).OfType<string>().Distinct().ToList() is { Count: > 0 } agencies ? Agencies(agencies) : NoAgencies;

    private static IEnumerable<string> DatesOf(ToldNews news)
    {
        var groups = news.ByOwner(news.OfNobody).Select(g => (g.Owner, Dates: Dates(g.Events))).Where(g => g.Dates.Count > 0).ToList();
        if (groups.Count == 0) return [NoEventDates];
        var undated = news.OfPerson.Count > 0 && news.OfPerson.TrueForAll(e => e.Date is null);
        return [.. undated ? [PersonUndated] : Array.Empty<string>(), .. groups.Select(g => NewsAnswerWords.DatesOf(g.Owner, g.Dates)), ProcedureDates];
    }

    private static List<string> Dates(IEnumerable<NewsEvent> events) =>
        [.. events.Where(e => e.Date is not null).GroupBy(e => e.DateValue is { } value ? Dated(value.ToString(), e.Date) : Undated(e.Date), StringComparer.Ordinal)
            .Select(g => On(Join(g.Select(ToldNews.Step).Distinct()), g.Key))];
}
