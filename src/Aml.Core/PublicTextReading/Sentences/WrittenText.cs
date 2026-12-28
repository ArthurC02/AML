using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Sentences;

public readonly record struct WrittenText
{
    private static readonly char[] TraditionalForms = Pairs("hans-hant.txt").Concat(Pairs("hans-hant-reading.txt"))
        .Aggregate(Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(c => (char)c).ToArray(), With);

    private readonly bool _withNames;

    private WrittenText(string written, string read, bool withNames = false) => (Written, Read, _withNames) = (written, read, withNames);

    public string Written { get; }
    public string Read { get; }
    internal bool ReadsAsWritten => ReferenceEquals(Written, Read);

    public static implicit operator WrittenText(string text) => Of(text);

    public static WrittenText Of(string text)
    {
        var written = TextFolding.ForReading(text);
        return new(written, FirstSimplified(written) < 0 ? written : string.Create(written.Length, written, Fold));
    }

    public static string ForCues(string text) => Of(text).Read;

    internal static char Traditional(char c) => TraditionalForms[c];

    internal WrittenText WithNames(char[] read) => read.AsSpan().SequenceEqual(Read) ? this : new(Written, new string(read), withNames: true);

    internal WrittenText WithoutNames() => _withNames ? Of(Written) : this;

    internal WrittenText Part(int start, int length)
    {
        if (length == Read.Length) return this;
        var read = Read.Substring(start, length);
        return new(ReadsAsWritten ? read : Written.Substring(start, length), read, _withNames);
    }

    internal WrittenText Part(int start) => Part(start, Read.Length - start);

    internal WrittenText Part(Capture found) => Part(found.Index, found.Length);

    internal string Cut(Capture found) => Written.Substring(found.Index, found.Length);

    internal IReadOnlyList<string> Writings(string part)
    {
        var written = Written;
        if (ReadsAsWritten || part.Length == 0) return [part];
        return [.. SentenceText.Occurrences(Read, part, StringComparison.Ordinal).Select(at => written.Substring(at, part.Length)).Distinct(StringComparer.Ordinal)];
    }

    internal string? FirstWriting(string part) => Writings(part) is [var first, ..] ? first : null;

    internal WrittenText WithoutWhiteSpace() => ReadsAsWritten ? Same(TextSpacing.RemoveWhiteSpace(Read)) : new(TextSpacing.RemoveWhiteSpace(Written), TextSpacing.RemoveWhiteSpace(Read), _withNames);

    internal WrittenText Trim(params char[] trimmed)
    {
        var start = Read.Length - Read.TrimStart(trimmed).Length;
        return Part(start, Read.AsSpan(start).TrimEnd(trimmed).Length);
    }

    internal IEnumerable<WrittenText> Split(char[] separators)
    {
        var (whole, at) = (this, 0);
        foreach (var part in Read.Split(separators))
        {
            yield return whole.Part(at, part.Length);
            at += part.Length + 1;
        }
    }

    private static WrittenText Same(string text) => new(text, text);

    private static int FirstSimplified(string text)
    {
        var (forms, i) = (TraditionalForms, 0);
        while (i < text.Length && forms[text[i]] == text[i]) i++;
        return i < text.Length ? i : -1;
    }

    private static void Fold(Span<char> read, string written)
    {
        for (var i = 0; i < read.Length; i++) read[i] = TraditionalForms[written[i]];
    }

    private static char[] With(char[] forms, (char Simplified, char Traditional) pair)
    {
        forms[pair.Simplified] = pair.Traditional;
        return forms;
    }

    private static IEnumerable<(char Simplified, char Traditional)> Pairs(string table) =>
        EmbeddedTables.Lines(table).Where(line => line.Length == 2).Select(line => (line[0], line[1]));
}
