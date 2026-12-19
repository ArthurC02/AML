using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>Every occurrence of a found name in the text, each a mention (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class NameOccurrences
{
    // MaxPerName, so one name cannot crowd out the others; 王明 in 王明華 is not a mention.
    internal static void AddAll(List<Mention> found, string text, string name, string key, string shown, NewsMatch match)
    {
        var added = 0;
        // At the cap nothing more is searched: the rest of a long text may hold only longer names.
        for (var at = NextMention(text, name, 0); at >= 0; at = added < Mention.MaxPerName ? NextMention(text, name, at + name.Length) : -1)
        {
            found.Add(new(at, name.Length, key, shown, match, null));
            added++;
        }
    }

    private static int NextMention(string text, string name, int from)
    {
        var at = text.IndexOf(name, from, StringComparison.OrdinalIgnoreCase);
        while (at >= 0 && (GoesOnAsLongerName(text, name.Length, at) || !SearchedNameForms.IsMention(text, at, at + name.Length))) at = text.IndexOf(name, at + name.Length, StringComparison.OrdinalIgnoreCase);
        return at;
    }

    // A two-character name followed by an ideograph that neither follows a name nor starts a role.
    internal static bool GoesOnAsLongerName(string text, int length, int at)
    {
        var next = at + length;
        return length == 2 && next < text.Length && CjkText.IsCjk(text[next]) && !NameCandidates.AfterName.Contains(text[next], StringComparison.Ordinal)
            && !SentenceText.StartsWithAny(text.AsSpan(next), NewsRoles.Roles);
    }
}
