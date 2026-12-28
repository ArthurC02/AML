using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading;

public sealed record NewsStated(
    IReadOnlyList<NewsIdentifier> Identifiers,
    bool ReadsCompletely,
    IReadOnlyList<StatedAge> Ages,
    int InvalidAges,
    IReadOnlyList<string> FullFormBirthDates,
    IReadOnlyList<StatedAge> FullFormAges,
    string? ChildRole)
{
    public static NewsStated Read(WrittenText text, IReadOnlyList<string> names)
    {
        var complete = true;
        var identifiers = NewsIdentifiers.Read(text, names, bounded: () => complete = false);
        var ages = StatedAges.Read(text, names);
        complete &= !ages.HoldsUnreadAge;
        var full = names.Where(SearchedNameForms.IsFullForm).ToList();
        var fullBirthDates = complete && !identifiers.Any(i => i.Kind == NewsIdentifierKind.BirthDate) ? []
            : NewsIdentifiers.Read(text, full, wholeMentionsAmong: names)
                .Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!).ToList();
        return new(identifiers, complete, ages.Ages, ages.InvalidAges, fullBirthDates, ages.FullFormAges,
            full.Count == 0 ? null : ImplausibleAgeAtDatedDocument.RoleAChildCannotHold(text, full, names));
    }
}
