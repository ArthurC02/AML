using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static class NameOccurrences
{
    internal static IEnumerable<int> Of(string text, string name) =>
        WordPlaces.Apart(text, name, StringComparison.OrdinalIgnoreCase)
            .Where(at => !GoesOnAsLongerName(text, name.Length, at) && SearchedNameForms.IsMention(text, at, at + name.Length));

    internal static bool GoesOnAsLongerName(string text, int length, int at)
    {
        var next = at + length;
        return length == 2 && next < text.Length && TextCharacters.IsCjk(text[next]) && !NameCandidates.AfterName.Contains(text[next], StringComparison.Ordinal)
            && !SentenceText.StartsWithAny(text.AsSpan(next), NewsRoles.Roles) && !NameCandidates.InCourt().IsMatch(text, next);
    }
}
