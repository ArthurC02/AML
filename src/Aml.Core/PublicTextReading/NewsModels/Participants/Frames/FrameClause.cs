using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record FrameClause(IReadOnlyList<string> Sentences, int SentenceIndex, int Left, int Right, string Span, int Depth, bool Cross)
{
    internal const int MaxDepth = 2, MaxEarlierSentence = 160;
    private const string SentenceEnds = "；;。！？";

    internal static readonly Regex Stop = new(@"另案|他案|前案|前科|本案|本件|另因|至於|另涉|另一起|[；;]");

    internal bool WholeSentence => Span == Sentences[SentenceIndex];

    internal static FrameClause Around(IReadOnlyList<string> sentences, EventOccurrence occurrence)
    {
        var line = sentences[occurrence.SentenceIndex];
        int left = ClauseStart(line, occurrence.Anchor), right = ClauseEnd(line, occurrence.End);
        return new(sentences, occurrence.SentenceIndex, left, right, line[left..right], 0, false);
    }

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
