using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static class EventQuery
{
    private const int EventMaxTokens = 512;
    internal const int EventCrop = 460;
    internal const long MentionOpen = 1, MentionClose = 2;

    internal static bool Fits(BertWordPiece tokenizer, string form, string sentence)
    {
        if (form.Length == 0 || sentence.Length > EventCrop || Input(tokenizer, form, sentence).Ids.Length >= EventMaxTokens) return false;
        var folded = TextFolding.NfkcKeepingLength(sentence, false);
        var name = TextFolding.NfkcKeepingLength(form, false);
        return name.Length > 0 && folded.Split(name, StringSplitOptions.None).Select(s => s.Length)
            .SequenceEqual(sentence.Split(form, StringSplitOptions.None).Select(s => s.Length));
    }

    internal static EncoderInput Input(BertWordPiece tokenizer, string mention, string sentence)
    {
        mention = TextFolding.NfkcKeepingLength(mention, false); sentence = TextFolding.NfkcKeepingLength(sentence, false);
        var at = Math.Max(sentence.IndexOf(mention, StringComparison.Ordinal), 0);
        var from = Math.Max(0, Math.Min(at - EventCrop / 2, sentence.Length - EventCrop));
        var crop = sentence.Substring(from, Math.Min(EventCrop, sentence.Length - from));
        var first = tokenizer.Encode(mention).Select(t => (long)t.Id).ToList();
        var pieces = mention.Length == 0 ? [crop] : crop.Split(mention, StringSplitOptions.None);
        var second = tokenizer.Encode(pieces[0]).Select(t => (long)t.Id).ToList();
        for (var k = 1; k < pieces.Length; k++)
        {
            second.Add(MentionOpen); second.AddRange(first); second.Add(MentionClose);
            second.AddRange(tokenizer.Encode(pieces[k]).Select(t => (long)t.Id));
        }
        var ids = new List<long>(EventMaxTokens) { tokenizer.Classification };
        ids.AddRange(first); ids.Add(tokenizer.Separator);
        var segment = ids.Count;
        ids.AddRange(second.Take(Math.Max(0, EventMaxTokens - 1 - segment))); ids.Add(tokenizer.Separator);
        return new([.. ids], [.. Enumerable.Range(0, ids.Count).Select(i => i < segment ? 0L : 1L)]);
    }
}
