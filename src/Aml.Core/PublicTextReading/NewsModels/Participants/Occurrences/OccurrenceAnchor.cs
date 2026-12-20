namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>One trigger of an occurrence: its end, the label's triggers in the sentence, the clause round it (the chunk), the
/// cue words written there, and which persons are named in its clause (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record OccurrenceAnchor(int Anchor, int End, int[] Cues, string Chunk, bool[] Same)
{
    private static readonly string[] PriorWords = ["曾經", "先前", "前案", "前科", "曾因", "刑滿", "前次", "前已", "曾遭"];
    private static readonly string[] OtherCaseWords = ["另案", "他案", "別案", "本案以外"];
    private static readonly string[] CurrentWords = ["此次", "這次", "本案", "本次", "本件"];
    private static readonly string[] JointWords = ["共同", "一同", "等人", "均", "分別", "一併", "一起"];
    private static readonly string[] RequestWords = ["聲請", "請求", "建請", "求處"];
    private static readonly string[] VictimWords = ["被害人", "受害者", "告訴人"];
    private static readonly string[] CounselWords = ["辯護人", "代理人", "律師", "證人"];

    internal bool Prior => Cue(PriorWords);
    internal bool OtherCase => Cue(OtherCaseWords);
    internal bool Current => Cue(CurrentWords);
    internal bool Joint => Cue(JointWords);
    internal bool Request => Cue(RequestWords);
    internal bool Victim => Cue(VictimWords);
    internal bool Counsel => Cue(CounselWords);

    private bool Cue(string[] terms) => terms.Any(t => Chunk.Contains(t, StringComparison.Ordinal));

    internal static OccurrenceAnchor Of(OccurrenceSentence sentence, int k, int anchor)
    {
        var (s, clause) = (sentence.Text, sentence.Clause);
        var end = anchor < 0 ? -1 : sentence.Triggers.First(t => t.At == anchor).End;
        var left = anchor < 0 ? 0 : ClauseStart(clause, anchor, anchor);
        var right = anchor < 0 ? s.Length : ClauseEnd(clause, anchor, end, s.Length);
        var same = sentence.Starts.Select(b => anchor >= 0 && b.Any(x => clause[x] == clause[anchor])).ToArray();
        return new(anchor, end, sentence.Cues(k), s[left..right], same);
    }

    private static int ClauseStart(int[] clause, int anchor, int left)
    {
        while (left > 0 && clause[left - 1] == clause[anchor]) left--;
        return left;
    }

    private static int ClauseEnd(int[] clause, int anchor, int right, int length)
    {
        while (right < length && clause[right] == clause[anchor]) right++;
        return right;
    }
}
