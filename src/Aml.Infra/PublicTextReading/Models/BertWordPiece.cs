using System.Globalization;
using System.Text;

namespace Aml.Infra.PublicTextReading.Models;

/// <summary>
/// The BERT tokenizer of bert-base-chinese as the training code ran it (Hugging Face BertNormalizer with clean_text and
/// handle_chinese_chars, no lower-casing; BertPreTokenizer; WordPiece), keeping each token's offsets in the input.
/// Written out because Microsoft.ML.Tokenizers drops characters this one keeps, such as ○ in 王○○.
/// </summary>
internal sealed class BertWordPiece
{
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

    public readonly record struct Token(int Id, int Start, int End);

    // Words: runs between whitespace, punctuation and CJK ideographs; each punctuation mark and each CJK ideograph is a
    // word of its own. The word being read is its kept text and the index in the input of each kept UTF-16 unit.
    public List<Token> Encode(string text)
    {
        var tokens = new List<Token>();
        var word = new StringBuilder();
        var at = new List<int>();
        var i = 0;
        while (i < text.Length) i += ReadUnit(text, i, word, at, tokens);
        EndWord(word, at, tokens);
        return tokens;
    }

    // The rune at i, or a lone surrogate: the UTF-16 units it takes.
    private int ReadUnit(string text, int i, StringBuilder word, List<int> at, List<Token> tokens)
    {
        if (!Rune.TryGetRuneAt(text, i, out var rune)) return 1;
        var n = rune.Utf16SequenceLength;
        if (IsRemoved(rune)) return n;
        if (Rune.IsWhiteSpace(rune)) { EndWord(word, at, tokens); return n; }
        if (IsPunctuation(rune) || IsCjk(rune.Value))
        {
            EndWord(word, at, tokens);
            Pieces(text.Substring(i, n), n == 1 ? [i] : [i, i + 1], tokens);
            return n;
        }
        word.Append(text, i, n);
        at.Add(i);
        if (n == 2) at.Add(i + 1);
        return n;
    }

    private void EndWord(StringBuilder word, List<int> at, List<Token> tokens)
    {
        if (word.Length == 0) return;
        Pieces(word.ToString(), at, tokens);
        word.Clear();
        at.Clear();
    }

    // As clean_text does first, U+0000, U+FFFD and control characters other than \t \n \r are removed: they split nothing,
    // so AB<U+200B>CD is one word ABCD. A lone surrogate is removed by ReadUnit.
    private static bool IsRemoved(Rune r) =>
        r.Value == 0 || r.Value == 0xFFFD || (r.Value is not ('\t' or '\n' or '\r') && IsControl(r));

    // Greedy longest match from the left; a word with a part outside the vocabulary is one [UNK].
    private void Pieces(string word, List<int> at, List<Token> tokens)
    {
        var unknown = new Token(Unknown, at[0], at[^1] + 1);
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

    // The longest piece of the word from `from` in the vocabulary (after the word's start written with ##), shortened a
    // character at a time, a surrogate pair whole: its end and id; id -1 when none is.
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
