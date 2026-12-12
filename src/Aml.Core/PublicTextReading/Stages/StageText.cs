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
            var next = text.IndexOfAny(separators, start, end - start) is >= 0 and var at ? at : end;
            yield return (start, next - start);
            start = next + 1;
        }
    }

    internal static IEnumerable<string> Sentences(string text) =>
        Spans(text, 0, text.Length, SentenceEnds).Select(s => text.Substring(s.Start, s.Length));

    internal static string Compact(string s) => TextSpacing.RemoveWhiteSpace(s);

    internal static bool ContainsAny(string text, string[] words)
    {
        var i = 0;
        while (i < words.Length && !text.Contains(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length;
    }

    internal static bool StartsWithAny(ReadOnlySpan<char> text, string[] words)
    {
        var i = 0;
        while (i < words.Length && !text.StartsWith(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length;
    }

    internal static bool EndsWithAny(ReadOnlySpan<char> text, string[] words) => EndingWord(text, words) is not null;

    /// <summary>The first of the words that ends the text, in the words' order.</summary>
    internal static string? EndingWord(ReadOnlySpan<char> text, string[] words)
    {
        var i = 0;
        while (i < words.Length && !text.EndsWith(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length ? words[i] : null;
    }

    public static bool IsCommonSurname(char c) => StageGlossary.CommonSurnames.Contains(c, StringComparison.Ordinal);

    // ponytail: the first 100 names: every sentence and clause is searched for each name.
    internal static bool MentionsAnyName(string sentence, IReadOnlyList<string> names) =>
        names.Take(StageGlossary.MaxNames).Any(n => n.Length > 1 && sentence.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>Every writing of the forms goes on with 的 / 之 and a relation word: the sentence speaks of the relative.</summary>
    internal static bool OnlyAsRelation(string sentence, IEnumerable<string> forms)
    {
        var writings = 0;
        foreach (var f in forms.Where(f => f.Length > 1)) writings = writings < 0 ? -1 : writings + RelationWritings(sentence, f);
        return writings > 0;
    }

    // The count of the form's writings, each going on with a relation; int.MinValue when one does not.
    private static int RelationWritings(string sentence, string form)
    {
        var count = 0;
        var at = sentence.IndexOf(form, StringComparison.Ordinal);
        for (; at >= 0 && GoesOnWithRelation(sentence, at + form.Length); at = sentence.IndexOf(form, at + 1, StringComparison.Ordinal)) count++;
        return at < 0 ? count : int.MinValue;
    }

    private static bool GoesOnWithRelation(string sentence, int at) =>
        StagePatterns.Relation().Match(sentence, at) is { Success: true } m && m.Index == at;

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
        var word = modal.Modal;
        var at = clause.IndexOf(word, StringComparison.Ordinal);
        while (at >= 0 && at + word.Length < before && InsideAnotherWord(clause, at, modal)) at = clause.IndexOf(word, at + 1, StringComparison.Ordinal);
        return at >= 0 && at + word.Length < before ? at + word.Length : before;
    }

    private static bool InsideAnotherWord(string clause, int at, (string Modal, string NotBefore, string NotAfter) modal)
    {
        var next = at + modal.Modal.Length;
        return (at > 0 && modal.NotBefore.Contains(clause[at - 1], StringComparison.Ordinal))
            || (next < clause.Length && modal.NotAfter.Contains(clause[next], StringComparison.Ordinal));
    }

    // At most one passive is read past, the first that ends the text before the keyword.
    internal static bool Negated(string clause, int keyword) => EndsWithAny(WithoutPassive(clause.AsSpan(0, keyword)), StageGlossary.Negations);

    internal static ReadOnlySpan<char> WithoutPassive(ReadOnlySpan<char> before)
    {
        var passives = StageGlossary.Passives;
        var i = 0;
        while (i < passives.Length && !before.EndsWith(passives[i], StringComparison.Ordinal)) i++;
        return i < passives.Length ? before[..^passives[i].Length] : before;
    }
}
