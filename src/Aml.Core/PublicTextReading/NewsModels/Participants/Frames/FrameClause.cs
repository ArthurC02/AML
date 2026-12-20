using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

/// <summary>The clause round a trigger, widened a clause at a time towards the persons it is about
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record FrameClause(IReadOnlyList<string> Sentences, int SentenceIndex, int Left, int Right, string Span, int Depth, bool Cross)
{
    internal const int MaxDepth = 2, MaxEarlierSentence = 160;
    private const string SentenceEnds = "；;。！？";

    internal static readonly Regex Stop = new(@"另案|他案|前案|前科|本案|本件|另因|至於|另涉|另一起|[；;]");

    internal static FrameClause Around(IReadOnlyList<string> sentences, int j, int at, int end)
    {
        var line = sentences[j];
        int left = ClauseStart(line, at), right = ClauseEnd(line, end);
        return new(sentences, j, left, right, line[left..right], 0, false);
    }

    /// <summary>The clause before, joined; at a sentence's start the sentence before, of at most <see cref="MaxEarlierSentence"/> characters, after which it
    /// widens no more; null where it stops: a sentence end, a stop word or a trigger in what would be added.</summary>
    internal FrameClause? Extend()
    {
        var line = Sentences[SentenceIndex];
        if (Left > 0 && !SentenceEnds.Contains(line[Left - 1])) return Within(line);
        return Left == 0 && SentenceIndex > 0 ? Across(Sentences[SentenceIndex - 1]) : null;
    }

    private FrameClause? Within(string line)
    {
        var next = ClauseStart(line, Left - 1);
        var prev = line[next..Left];
        return Stop.IsMatch(prev) || EventTriggers.Placed(prev).Count != 0 ? null : this with { Left = next, Span = line[next..Right], Depth = Depth + 1 };
    }

    private FrameClause? Across(string prev) =>
        prev.Length > MaxEarlierSentence || Stop.IsMatch(prev) || EventTriggers.Placed(prev).Count != 0 ? null
            : this with { Span = prev + "\n" + Span, Depth = Depth + 1, Cross = true };

    private static int ClauseStart(string line, int i)
    {
        while (i > 0 && !ClauseMarks.Cuts.Contains(line[i - 1])) i--;
        return i;
    }

    private static int ClauseEnd(string line, int i)
    {
        while (i < line.Length && !ClauseMarks.Cuts.Contains(line[i])) i++;
        return i;
    }
}
