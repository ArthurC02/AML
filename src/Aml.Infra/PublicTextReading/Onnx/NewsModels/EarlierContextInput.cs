namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static class EarlierContextInput
{
    private const int MaxQuestion = 280, MaxInput = 320, MaxEarlier = 120;

    internal static (int[] Ids, int Segment)? Assemble(BertWordPiece tokenizer, string form, string sentence, string earlier)
    {
        var (ids, types) = EventQuery.Input(tokenizer, form, sentence);
        var cut = Array.IndexOf(types, 1L);
        if (cut < 2 || ids.Length > MaxQuestion) return null;
        var (before, beforeTypes) = EventQuery.Input(tokenizer, form, earlier);
        var words = Crop(before[Array.IndexOf(beforeTypes, 1L)..^1], Math.Min(MaxEarlier, MaxInput - ids.Length - 1));
        var open = Array.LastIndexOf(words, EventQuery.MentionOpen);
        if (open > Array.LastIndexOf(words, EventQuery.MentionClose)) words = words[..open];
        if (words.Length == 0) return null;
        return ([.. ids.Take(cut).Concat(words).Append(tokenizer.Separator).Concat(ids.Skip(cut)).Select(x => (int)x)], cut + words.Length + 1);
    }

    private static long[] Crop(long[] words, int room)
    {
        if (words.Length <= room) return words;
        var start = Array.IndexOf(words, EventQuery.MentionOpen);
        var from = start < 0 ? words.Length - room : Math.Clamp(start - room / 4, 0, words.Length - room);
        return words[from..(from + room)];
    }
}
