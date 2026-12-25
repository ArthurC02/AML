using Aml.Core.PublicTextReading.Ages;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;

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
    public static NewsStated Read(string text, IReadOnlyList<string> names)
    {
        var complete = true;
        var identifiers = NewsIdentifiers.Read(text, names, bounded: () => complete = false);
        var ages = StatedAges.FindBoth(text, names);
        complete &= !ages.HoldsUnreadAge;
        var full = names.Where(SearchedNameForms.IsFullForm).ToList();
        var fullBirthDates = complete && !identifiers.Any(i => i.Kind == NewsIdentifierKind.BirthDate) ? []
            : NewsIdentifiers.Read(text, full, wholeWords: true, wholeMentions: true, among: names)
                .Where(i => i.Kind == NewsIdentifierKind.BirthDate && !string.IsNullOrEmpty(i.Text)).Select(i => i.Text!).ToList();
        return new(identifiers, complete, ages.Ages, ages.InvalidAges, fullBirthDates, ages.FullFormAges,
            full.Count == 0 ? null : ImplausibleAgeAtDatedDocument.RoleAChildCannotHold(text, full, names));
    }
}
