using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.IdentityAdjudication.PairEvidence.Notes;

internal static class NotesSentences
{
    private const int MaxLineStartLookAhead = 300, MaxWrappedLines = 4;

    private static readonly string[] Abbreviations = ["Mr", "Mrs", "Ms", "Dr", "Prof", "Jr", "Sr", "St"];

    internal readonly record struct Span(int From, string Sentence);

    internal static IEnumerable<Span> Of(string text, bool lineEnds = false, bool cjkEnds = false)
    {
        bool Ends(char c) => (lineEnds && c == '\n') || (cjkEnds && TextCharacters.IsCjkSentenceEnd(c));
        int[] ends = [.. Enumerable.Range(0, text.Length).Where(i => Ends(text[i]) || EndsSentence(text, i)), text.Length];
        return ends.Select((to, k) => (From: k == 0 ? 0 : ends[k - 1] + 1, To: to)).Where(s => s.To > s.From).Select(s => new Span(s.From, text[s.From..s.To]));
    }

    private static bool EndsSentence(string text, int at)
    {
        var c = text[at];
        return c is ';' || (c is '.' or '!' or '?' && at + 2 < text.Length && char.IsWhiteSpace(text[at + 1]) && (char.IsUpper(text[at + 2]) || text[at + 2] is '"' or '(')
                && !(c == '.' && IsAbbreviationDot(text, at)));
    }

    private static bool IsAbbreviationDot(string text, int dot)
    {
        var from = dot;
        while (from > 0 && char.IsLetter(text[from - 1])) from--;
        return Abbreviations.Contains(text[from..dot], StringComparer.Ordinal);
    }

    internal static IEnumerable<Span> BirthLineOpenings(string text)
    {
        List<int> starts = [0];
        for (var at = text.IndexOf('\n', StringComparison.Ordinal); at >= 0; at = text.IndexOf('\n', at + 1)) starts.Add(at + 1);
        return from l in Enumerable.Range(0, starts.Count)
               where MayHoldBirth(text.AsSpan(starts[l], Math.Min(MaxLineStartLookAhead, text.Length - starts[l])))
               from end in Enumerable.Range(l, MaxWrappedLines).Select(j => j + 1 < starts.Count ? starts[j + 1] - 1 : text.Length)
                   .Append(text.Length).Distinct()
               let cut = Math.Min(end, starts[l] + MaxLineStartLookAhead)
               let to = cut == end || char.IsWhiteSpace(text[cut]) ? cut : Math.Max(starts[l], text.LastIndexOfAny([' ', '\n'], cut - 1, cut - starts[l]))
               let first = Of(text[starts[l]..to].Replace('\n', ' '), cjkEnds: true).FirstOrDefault()
               where first.Sentence is not null
               select first with { From = starts[l] };
    }

    internal static bool MayHoldBirth(ReadOnlySpan<char> text)
    {
        var words = NotesEventWords.Births;
        var i = 0;
        while (i < words.Length && !text.Contains(words[i], StringComparison.OrdinalIgnoreCase)) i++;
        return i < words.Length;
    }
}
