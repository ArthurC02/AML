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

    internal static SentencePositions Of(string text, IReadOnlyList<string> sentences, IReadOnlyList<TextToken> tokens)
    {
        var counts = TextSpacing.NonWhiteSpaceBefore(text);
        var map = new int[sentences.Count][];
        var at = 0;
        for (var j = 0; j < sentences.Count; j++)
        {
            map[j] = [.. TextSpacing.NonWhiteSpaceBefore(sentences[j]).Select(c => at + c)];
            at = map[j][^1];
        }
        return new([.. tokens.Select(t => counts[t.Start])], map);
    }

    internal int Position(int sentence, int index) => map[sentence][index];

    internal int Token(int position)
    {
        var i = Array.BinarySearch(starts, position);
        if (i < 0) i = Math.Max(0, ~i - 1);
        return FirstToken + i;
    }

    internal (int CentreToken, int PersonToken, int MidpointToken) Vectors(int sentence, OccurrenceAnchor place, int[] mentions)
    {
        if (sentence < 0) return (0, 0, 0);
        var centre = place.Anchor < 0 ? (map[sentence][0] + map[sentence][^1]) / 2 : map[sentence][(place.Anchor + place.End - 1) / 2];
        var person = mentions.Length == 0 ? -1 : mentions.MinBy(t => Math.Abs(centre - t));
        return (Token(centre), person < 0 ? 0 : Token(person), person < 0 ? 0 : Token((centre + person) / 2));
    }
}
