using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class QueryAnchors
{
    // From version 2 each context row carries the query sentence's anchor flags.
    internal static float[,] Anchored(int version, float[,] values, string normalized, string mention, string sentence)
    {
        if (version < 2) return values;
        var flags = EventAnchors(normalized, mention, TextFolding.NfkcKeepingLength(sentence, false));
        if (flags.GetLength(0) != values.GetLength(0)) throw new InvalidDataException("Query anchors differ from the source mention contexts");
        return WithAnchors(values, flags);
    }

    internal static float[,] WithAnchors(float[,] values, float[,] flags)
    {
        var augmented = new float[values.GetLength(0), values.GetLength(1) + 3];
        for (var i = 0; i < values.GetLength(0); i++) WriteAnchoredRow(augmented, values, flags, i);
        return augmented;
    }

    private static void WriteAnchoredRow(float[,] augmented, float[,] values, float[,] flags, int i)
    {
        for (var j = 0; j < values.GetLength(1); j++) augmented[i, j] = values[i, j];
        for (var j = 0; j < 3; j++) augmented[i, values.GetLength(1) + j] = flags[i, j];
    }

    internal static float[,] EventAnchors(string text, string mention, string sentence)
    {
        var mentions = MentionContexts.Occurrences(text, mention);
        var flags = new float[mentions.Count + 1, 3];
        foreach (var (start, end) in MentionContexts.Occurrences(text, sentence)) MarkAnchors(flags, mentions, start, end);
        return flags;
    }

    private enum Placement { Inside, Before, After, Across }

    private static Placement Place((int Start, int End) mention, int start, int end) =>
        mention.Start >= start && mention.End <= end ? Placement.Inside
        : mention.End <= start ? Placement.Before
        : mention.Start >= end ? Placement.After
        : Placement.Across;

    // Row i + 1 is mention i; columns: inside, last before, first after.
    internal static void MarkAnchors(float[,] flags, List<(int Start, int End)> mentions, int start, int end)
    {
        int before = 0, after = 0;
        for (var i = 0; i < mentions.Count; i++)
        {
            var place = Place(mentions[i], start, end);
            flags[i + 1, 0] = place == Placement.Inside ? 1 : flags[i + 1, 0];
            before = place == Placement.Before ? i + 1 : before;
            after = place == Placement.After && after == 0 ? i + 1 : after;
        }
        if (before != 0) flags[before, 1] = 1;
        if (after != 0) flags[after, 2] = 1;
    }
}
