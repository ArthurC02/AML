using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.NewsModels.Participants;

/// <summary>Places in the text counted without white space, so a sentence's character and a token meet; the three token vectors
/// an occurrence reads (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed class SentencePositions
{
    /// <summary>Vector 0 is all zeros; token t of the text is vector t + 1.</summary>
    internal const int FirstToken = 1;

    private readonly int[] starts;
    private readonly int[][] map;

    private SentencePositions(int[] starts, int[][] map)
    {
        this.starts = starts;
        this.map = map;
    }

    /// <summary>Null when the sentences do not hold the text's characters other than white space, in order.</summary>
    internal static SentencePositions? Of(string text, IReadOnlyList<string> sentences, IReadOnlyList<TextToken> tokens)
    {
        var counts = TextSpacing.NonWhiteSpaceBefore(text);
        var map = new int[sentences.Count][];
        var at = 0;
        for (var j = 0; j < sentences.Count; j++) at = Map(sentences[j], at, map, j);
        return at == counts[^1] ? new([.. tokens.Select(t => counts[t.Start])], map) : null;
    }

    private static int Map(string sentence, int at, int[][] map, int j)
    {
        var counts = TextSpacing.NonWhiteSpaceBefore(sentence);
        map[j] = [.. counts.Select(c => at + c)];
        return at + counts[^1];
    }

    internal int Position(int sentence, int index) => map[sentence][index];

    /// <summary>The vector of the token holding the place, else of the token before it.</summary>
    internal int Token(int position)
    {
        var i = Array.BinarySearch(starts, position);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return FirstToken + i;
    }

    /// <summary>The trigger's centre (the sentence's without a trigger), the person's mention nearest it and their midpoint; all
    /// zero for a sentence not placed once in the text, and zero for a person not named.</summary>
    internal (int Centre, int Person, int Midpoint) Vectors(int sentence, int anchor, int end, int[] mentions)
    {
        if (sentence < 0) return (0, 0, 0);
        var centre = anchor < 0 ? (map[sentence][0] + map[sentence][^1]) / 2 : map[sentence][(anchor + end - 1) / 2];
        var person = mentions.Length == 0 ? -1 : mentions.MinBy(t => Math.Abs(centre - t));
        return (Token(centre), person < 0 ? 0 : Token(person), person < 0 ? 0 : Token((centre + person) / 2));
    }
}
