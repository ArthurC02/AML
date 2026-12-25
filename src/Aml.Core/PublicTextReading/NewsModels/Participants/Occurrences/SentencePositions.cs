using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal sealed class SentencePositions
{
    internal const int FirstToken = 1;

    private readonly int[] starts;
    private readonly int[][] map;

    private SentencePositions(int[] starts, int[][] map)
    {
        this.starts = starts;
        this.map = map;
    }

    internal static SentencePositions? Of(string text, IReadOnlyList<string> sentences, IReadOnlyList<TextToken> tokens)
    {
        if (!Enumerable.Range(0, tokens.Count).All(i => tokens[i].Start >= (i == 0 ? 0 : tokens[i - 1].Start) && tokens[i].Start <= tokens[i].End && tokens[i].End <= text.Length))
            return null;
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

    internal int Token(int position)
    {
        var i = Array.BinarySearch(starts, position);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return FirstToken + i;
    }

    internal (int Centre, int Person, int Midpoint) Vectors(int sentence, int anchor, int end, int[] mentions)
    {
        if (sentence < 0) return (0, 0, 0);
        var centre = anchor < 0 ? (map[sentence][0] + map[sentence][^1]) / 2 : map[sentence][(anchor + end - 1) / 2];
        var person = mentions.Length == 0 ? -1 : mentions.MinBy(t => Math.Abs(centre - t));
        return (Token(centre), person < 0 ? 0 : Token(person), person < 0 ? 0 : Token((centre + person) / 2));
    }
}
