using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

/// <summary>The second look's sentences and its lengths in code points, as the measured pipeline cut and counted them.</summary>
internal static class SecondLookText
{
    internal static IEnumerable<Range> Sentences(string text) => Pieces(text).Where(p => p.End.Value > p.Start.Value);

    // A sentence end stays with its sentence, a line break with neither; blank pieces too.
    private static IEnumerable<Range> Pieces(string text)
    {
        for (var start = 0; start <= text.Length;)
        {
            var i = PieceEnd(text, start);
            yield return Trim(text, start, i < text.Length && !TextCharacters.IsLineBreak(text[i]) ? i + 1 : i);
            start = i + 1;
        }
    }

    // The first line break or sentence end at or after start; the text's length when there is none.
    private static int PieceEnd(string text, int start)
    {
        while (start < text.Length && !TextCharacters.IsLineBreak(text[start]) && !TextCharacters.IsSentenceEnd(text[start])) start++;
        return start;
    }

    internal static Range Trim(string text, int start, int end)
    {
        while (start < end && TextCharacters.IsWhiteSpaceOrInformationSeparator(text[start])) start++;
        while (end > start && TextCharacters.IsWhiteSpaceOrInformationSeparator(text[end - 1])) end--;
        return start..end;
    }

    internal static int CodePointCount(ReadOnlySpan<char> text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes()) count++;
        return count;
    }

    internal static int Advance(string text, int start, int count)
    {
        while (count-- > 0 && start < text.Length) start += char.IsSurrogatePair(text, start) ? 2 : 1;
        return start;
    }

    internal static int Retreat(string text, int end) => end - (end > 1 && char.IsSurrogatePair(text, end - 2) ? 2 : 1);
}
