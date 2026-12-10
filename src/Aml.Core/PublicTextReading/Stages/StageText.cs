using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Stages;

/// <summary>The mechanics of reading text that know nothing of stages; their words are in <see cref="StageGlossary"/>.</summary>
public static class StageText
{
    internal static readonly char[] SentenceEnds = TextCharacters.CjkSentenceOrLineEnds.ToCharArray(), ClauseEnds = ['，', ','];

    // As string.Split cuts text[from..from+length], without allocating the pieces.
    internal static IEnumerable<(int Start, int Length)> Spans(string text, int from, int length, char[] separators)
    {
        var end = from + length;
        for (var start = from; start <= end;)
        {
            var next = text.IndexOfAny(separators, start, end - start);
            if (next < 0) next = end;
            yield return (start, next - start);
            start = next + 1;
        }
    }

    internal static IEnumerable<string> Sentences(string text) =>
        Spans(text, 0, text.Length, SentenceEnds).Select(s => text.Substring(s.Start, s.Length));

    internal static string Compact(string s) => TextSpacing.RemoveWhiteSpace(s);

    internal static bool ContainsAny(string text, string[] words)
    {
        foreach (var w in words)
            if (text.Contains(w, StringComparison.Ordinal)) return true;
        return false;
    }

    internal static bool StartsWithAny(ReadOnlySpan<char> text, string[] words)
    {
        foreach (var w in words)
            if (text.StartsWith(w, StringComparison.Ordinal)) return true;
        return false;
    }

    public static bool IsCommonSurname(char c) => StageGlossary.CommonSurnames.Contains(c, StringComparison.Ordinal);

    // ponytail: the first 100 names: every sentence and clause is searched for each name.
    internal static bool MentionsAnyName(string sentence, IReadOnlyList<string> names) =>
        names.Take(StageGlossary.MaxNames).Any(n => n.Length > 1 && sentence.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every writing of the forms goes on with 的 / 之 and a relation word: the sentence speaks of the relative.</summary>
    internal static bool OnlyAsRelation(string sentence, IEnumerable<string> forms)
    {
        var any = false;
        foreach (var f in forms.Where(f => f.Length > 1))
            for (var at = sentence.IndexOf(f, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(f, at + 1, StringComparison.Ordinal))
            {
                if (StagePatterns.Relation().Match(sentence, at + f.Length) is not { Success: true } m || m.Index != at + f.Length) return false;
                any = true;
            }
        return any;
    }

    // int.MaxValue when there is none.
    internal static int FirstModalEnd(string clause) => FirstModalEnd(clause, StageGlossary.Modals);

    internal static int FirstModalEnd(string clause, (string Modal, string NotBefore, string NotAfter)[] modals)
    {
        var first = int.MaxValue;
        foreach (var modal in modals) first = ModalEnd(clause, modal, first);
        return first;
    }

    private static int ModalEnd(string clause, (string Modal, string NotBefore, string NotAfter) modal, int before)
    {
        var (word, notBefore, notAfter) = modal;
        for (var at = clause.IndexOf(word, StringComparison.Ordinal); at >= 0 && at + word.Length < before; at = clause.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var next = at + word.Length;
            if (at > 0 && notBefore.Contains(clause[at - 1], StringComparison.Ordinal)) continue;
            if (next < clause.Length && notAfter.Contains(clause[next], StringComparison.Ordinal)) continue;
            return next;
        }
        return before;
    }

    internal static bool Negated(string clause, int keyword)
    {
        var before = clause.AsSpan(0, keyword);
        foreach (var passive in StageGlossary.Passives)
            if (before.EndsWith(passive, StringComparison.Ordinal)) { before = before[..^passive.Length]; break; }
        foreach (var negation in StageGlossary.Negations)
            if (before.EndsWith(negation, StringComparison.Ordinal)) return true;
        return false;
    }
}
