using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Sentences;

internal static class SentenceText
{
    internal static readonly char[] SentenceEnds = TextCharacters.CjkSentenceOrLineEnds.ToCharArray(), ClauseEnds = ['，', ','];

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

    internal static string? EndingWord(ReadOnlySpan<char> text, string[] words)
    {
        var i = 0;
        while (i < words.Length && !text.EndsWith(words[i], StringComparison.Ordinal)) i++;
        return i < words.Length ? words[i] : null;
    }

    internal static bool MentionsAnyName(string sentence, IReadOnlyList<string> names) =>
        names.Take(SentenceWords.MaxNames).Any(n => n.Length > 1 && sentence.Contains(n, StringComparison.OrdinalIgnoreCase));

    internal static bool OnlyAsRelation(string sentence, IEnumerable<string> forms)
    {
        var writings = 0;
        foreach (var f in forms.Where(f => f.Length > 1)) writings = writings < 0 ? -1 : writings + RelationWritings(sentence, f);
        return writings > 0;
    }

    private static int RelationWritings(string sentence, string form)
    {
        var count = 0;
        var at = sentence.IndexOf(form, StringComparison.Ordinal);
        for (; at >= 0 && GoesOnWithRelation(sentence, at + form.Length); at = sentence.IndexOf(form, at + 1, StringComparison.Ordinal)) count++;
        return at < 0 ? count : int.MinValue;
    }

    private static bool GoesOnWithRelation(string sentence, int at) =>
        SentencePatterns.Relation().Match(sentence, at) is { Success: true } m && m.Index == at;

    internal static int FirstModalEnd(string clause) => FirstModalEnd(clause, SentenceWords.Modals);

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

    internal static bool Negated(string clause, int keyword) => EndsWithAny(WithoutPassive(clause.AsSpan(0, keyword)), SentenceWords.Negations);

    internal static ReadOnlySpan<char> WithoutPassive(ReadOnlySpan<char> before)
    {
        var passives = SentenceWords.Passives;
        var i = 0;
        while (i < passives.Length && !before.EndsWith(passives[i], StringComparison.Ordinal)) i++;
        return i < passives.Length ? before[..^passives[i].Length] : before;
    }
}
