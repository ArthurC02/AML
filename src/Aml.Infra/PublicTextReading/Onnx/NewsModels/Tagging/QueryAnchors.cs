using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class QueryAnchors
{
    internal static float[,] WithAnchors(float[,] values, float[,] flags)
    {
        if (flags.GetLength(0) != values.GetLength(0)) throw new InvalidDataException("Query anchors differ from the source mention contexts");
        int rows = values.GetLength(0), own = values.GetLength(1), width = own + 3;
        var augmented = new float[rows, width];
        for (var i = 0; i < rows; i++)
        {
            Array.Copy(values, i * own, augmented, i * width, own);
            Array.Copy(flags, i * 3, augmented, i * width + own, 3);
        }
        return augmented;
    }

    internal static float[,] EventAnchors(string text, string mention, string sentence)
    {
        var mentions = MentionContexts.Occurrences(text, mention);
        var flags = new float[mentions.Count + 1, 3];
        foreach (var span in MentionContexts.Occurrences(text, TextFolding.NfkcKeepingLength(sentence, false))) MarkAnchors(flags, mentions, span);
        return flags;
    }

    private enum Placement { Inside, Before, After, Across }

    private static Placement Place((int Start, int End) mention, (int Start, int End) sentence)
    {
        if (mention.Start >= sentence.Start && mention.End <= sentence.End) return Placement.Inside;
        if (mention.End <= sentence.Start) return Placement.Before;
        return mention.Start >= sentence.End ? Placement.After : Placement.Across;
    }

    internal static void MarkAnchors(float[,] flags, List<(int Start, int End)> mentions, (int Start, int End) sentence)
    {
        int before = 0, after = 0;
        for (var i = 0; i < mentions.Count; i++)
        {
            var place = Place(mentions[i], sentence);
            flags[i + 1, 0] = place == Placement.Inside ? 1 : flags[i + 1, 0];
            before = place == Placement.Before ? i + 1 : before;
            after = place == Placement.After && after == 0 ? i + 1 : after;
        }
        if (before != 0) flags[before, 1] = 1;
        if (after != 0) flags[after, 2] = 1;
    }
}
