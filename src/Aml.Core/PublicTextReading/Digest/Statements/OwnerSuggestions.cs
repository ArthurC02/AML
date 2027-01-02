using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest.Statements;

internal static class OwnerSuggestions
{
    private static readonly char[] QuoteEnds = ['。', '…'];

    public static IReadOnlyList<NewsEvent> EventsWithOwnersSuggested(this NewsDigest digest)
    {
        var events = digest.Events.WithOverturned().WithVacated(digest.People);
        if (digest.People.FirstOrDefault(p => p.Match == NewsMatch.ProfileName) is not { Party: null or NewsPartyRole.Suspect } person) return events;
        var read = (digest.Model?.Entities ?? []).Where(e => !e.Organisation).ToList();
        var own = read.FindAll(e => e is { ProfileName: true, Party: NewsPartyRole.Suspect });
        var byTheRules = digest.Events.Where(e => e.IsOfThePerson).Select(e => (e.Type, e.Certainty)).ToHashSet();
        bool MayBeThePersons(NewsEvent told) => told.ActorBlank == NewsActorBlank.Unresolved && !byTheRules.Contains((told.Type, told.Certainty))
            && own.Exists(e => Tells(e, told)) && !OwnerForms.OtherCase().IsMatch(told.Quote) && !NamesAnotherParty(told.Quote, digest.People, read)
            && !NamesFirmOf(WrittenText.ForCues(person.Name), WrittenText.ForCues(told.Quote));
        return [.. events.Select(e => MayBeThePersons(e) ? e with { SuggestedOwner = person.Name } : e)];
    }

    private static bool NamesFirmOf(string person, string quote) =>
        WordPlaces.Apart(quote, person, StringComparison.Ordinal).Any(at => OwnerForms.NamesFirm().IsMatch(quote, at + person.Length));

    private static bool NamesAnotherParty(string quote, IReadOnlyList<NewsPerson> people, List<NewsModelEntity> read) =>
        people.Where(p => p.Match != NewsMatch.ProfileName && p.Party != NewsPartyRole.Official).Select(p => p.Name)
            .Concat(read.Where(e => !e.ProfileName && e.Party != NewsPartyRole.Official).SelectMany(e => e.OtherForms.Append(e.Name)))
            .Any(name => name.Length > 1 && quote.Contains(name, StringComparison.Ordinal));

    private static bool Tells(NewsModelEntity entity, NewsEvent told) =>
        entity.Events.Any(read => (read.Type, read.Certainty) == (told.Type, told.Certainty) && IsSamePassage(Bare(read.Quote), Bare(told.Quote)));

    private static bool IsSamePassage(string one, string other) =>
        one.Length > 0 && other.Length > 0 && (one.Contains(other, StringComparison.Ordinal) || other.Contains(one, StringComparison.Ordinal));

    private static string Bare(string quote) => quote.Trim().TrimEnd(QuoteEnds);
}
