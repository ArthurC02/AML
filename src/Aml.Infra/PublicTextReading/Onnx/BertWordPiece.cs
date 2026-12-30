using System.Globalization;
using System.Text;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Infra.PublicTextReading.Onnx;

internal sealed class BertWordPiece
{
    internal const long MentionOpen = 1, MentionClose = 2;
    private const int MaxWordChars = 100;
    private readonly Dictionary<string, int> vocab;

    public BertWordPiece(string vocabFile)
    {
        vocab = File.ReadLines(vocabFile).Select((w, i) => (w, i)).ToDictionary(x => x.w, x => x.i, StringComparer.Ordinal);
        Unknown = vocab["[UNK]"]; Classification = vocab["[CLS]"]; Separator = vocab["[SEP]"];
    }

    public int Unknown { get; }
    public int Classification { get; }
    public int Separator { get; }

    public List<TextToken> Encode(string text)
    {
        var reading = new Reading(this, text);
        var i = 0;
        while (i < text.Length) i += reading.ReadUnit(i);
        reading.EndWord();
        return reading.Tokens;
    }

    private sealed class Reading(BertWordPiece vocabulary, string text)
    {
        private readonly StringBuilder word = new();
        private readonly List<int> at = [];

        internal List<TextToken> Tokens { get; } = [];

        internal int ReadUnit(int i)
        {
            if (!Rune.TryGetRuneAt(text, i, out var rune)) return 1;
            var n = rune.Utf16SequenceLength;
            if (IsRemoved(rune)) return n;
            if (Rune.IsWhiteSpace(rune)) { EndWord(); return n; }
            if (IsPunctuation(rune) || IsCjk(rune.Value))
            {
                EndWord();
                vocabulary.Pieces(text.Substring(i, n), n == 1 ? [i] : [i, i + 1], Tokens);
                return n;
            }
            word.Append(text, i, n);
            at.Add(i);
            if (n == 2) at.Add(i + 1);
            return n;
        }

        internal void EndWord()
        {
            if (word.Length == 0) return;
            vocabulary.Pieces(word.ToString(), at, Tokens);
            word.Clear();
            at.Clear();
        }
    }

    private static bool IsRemoved(Rune r) =>
        r.Value == 0 || r.Value == 0xFFFD || (r.Value is not ('\t' or '\n' or '\r') && IsControl(r));

    private void Pieces(string word, List<int> at, List<TextToken> tokens)
    {
        var unknown = new TextToken(Unknown, at[0], at[^1] + 1);
        if (word.EnumerateRunes().Count() > MaxWordChars) { tokens.Add(unknown); return; }
        var first = tokens.Count;
        var from = 0;
        while (from < word.Length && LongestPiece(word, from) is var (to, id) && id >= 0)
        {
            tokens.Add(new(id, at[from], at[to - 1] + 1));
            from = to;
        }
        if (from == word.Length) return;
        tokens.RemoveRange(first, tokens.Count - first);
        tokens.Add(unknown);
    }

    private (int To, int Id) LongestPiece(string word, int from)
    {
        var to = word.Length;
        var id = -1;
        while (to > from && !vocab.TryGetValue(from > 0 ? "##" + word[from..to] : word[from..to], out id)) to = Shorter(word, from, to);
        return (to, to > from ? id : -1);
    }

    private static int Shorter(string word, int from, int to) => to - 1 > from && char.IsLowSurrogate(word[to - 1]) ? to - 2 : to - 1;

    private static bool IsControl(Rune r) =>
        Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
            or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned;

    private static bool IsPunctuation(Rune r) =>
        r.Value is >= 33 and <= 47 or >= 58 and <= 64 or >= 91 and <= 96 or >= 123 and <= 126
        || Rune.GetUnicodeCategory(r) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation
            or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation;

    private static bool IsCjk(int cp) =>
        cp is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0x20000 and <= 0x2A6DF or >= 0x2A700 and <= 0x2B73F
            or >= 0x2B740 and <= 0x2B81F or >= 0x2B820 and <= 0x2CEAF or >= 0xF900 and <= 0xFAFF or >= 0x2F800 and <= 0x2FA1F;
}
