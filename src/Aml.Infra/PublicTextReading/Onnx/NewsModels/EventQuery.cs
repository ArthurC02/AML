using System.Text.RegularExpressions;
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

    internal static string? EventCaption(string text)
    {
        var normalized = TextFolding.NfkcKeepingLength(text, false);
        var match = Regex.Match(normalized, @"^[ \t\u3000]*主[ \t\u3000\r\n]*文[ \t\u3000]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        return match.Success && match.Index > 0 ? normalized[..match.Index] : null;
    }

    internal static EncoderInput CaptionObservation(EncoderInput query, string? caption, string mention)
    {
        if (query.Ids.Length >= EventMaxTokens) return query;
        return new([.. query.Ids, CaptionMarker(caption, TextFolding.NfkcKeepingLength(mention, false))], [.. query.Types, 1L]);
    }

    private static long CaptionMarker(string? caption, string mention)
    {
        if (caption is null || mention.Length == 0) return 5L;
        return caption.Contains(mention, StringComparison.Ordinal) ? 3L : 4L;
    }
}
