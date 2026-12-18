namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

/// <summary>The earlier-context reader's input: the event question with the earlier text's words between the form and the sentence
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class EarlierContextInput
{
    private const int MaxQuestion = 280, MaxInput = 320, MaxEarlier = 120;
    private const long MentionOpen = 1, MentionClose = 2;

    internal static (int[] Ids, int Segment)? Assemble(BertWordPiece tokenizer, string form, string sentence, string earlier)
    {
        var (ids, types) = EventQuery.Input(tokenizer, form, sentence);
        var cut = Array.IndexOf(types, 1L);
        if (cut < 2 || ids.Length > MaxQuestion) return null;
        var (before, beforeTypes) = EventQuery.Input(tokenizer, form, earlier);
        var words = Crop(before[Array.IndexOf(beforeTypes, 1L)..^1], Math.Min(MaxEarlier, MaxInput - ids.Length - 1));
        var open = Array.LastIndexOf(words, MentionOpen);
        if (open > Array.LastIndexOf(words, MentionClose)) words = words[..open];
        if (words.Length == 0) return null;
        return ([.. ids.Take(cut).Concat(words).Append(tokenizer.Separator).Concat(ids.Skip(cut)).Select(x => (int)x)], cut + words.Length + 1);
    }

    // A quarter of the room before the first marked form, else the end.
    private static long[] Crop(long[] words, int room)
    {
        if (words.Length <= room) return words;
        var start = Array.IndexOf(words, MentionOpen);
        var from = start < 0 ? words.Length - room : Math.Clamp(start - room / 4, 0, words.Length - room);
        return words[from..(from + room)];
    }
}
