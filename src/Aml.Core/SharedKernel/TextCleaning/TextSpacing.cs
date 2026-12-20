using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.TextCleaning;

/// <summary>The white-space operations, each with its users (extraction-and-normalization.md#text-cleaning).</summary>
public static partial class TextSpacing
{
    public static string RemoveWhiteSpace(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>For each index of <paramref name="s"/> and its end, how many characters before it are not white space.</summary>
    public static int[] NonWhiteSpaceBefore(string s)
    {
        var counts = new int[s.Length + 1];
        for (var i = 0; i < s.Length; i++) counts[i + 1] = counts[i] + (char.IsWhiteSpace(s[i]) ? 0 : 1);
        return counts;
    }

    /// <summary><paramref name="s"/> without the full stops, exclamation and question marks at its end (the semicolon kept).</summary>
    public static string TrimEndFullStops(string s) => s.TrimEnd('。', '！', '？');

    public static string RemoveWhiteSpaceAndInformationSeparators(string s) =>
        string.Concat(s.Where(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)));

    /// <summary>Offsets: the index in <paramref name="s"/> of each character kept, so a match maps back to the text as written.</summary>
    public static (string Text, List<int> Offsets) RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(string s)
    {
        var offsets = new List<int>(s.Length);
        CollectionsMarshal.SetCount(offsets, s.Length);
        var at = CollectionsMarshal.AsSpan(offsets);
        var compact = ArrayPool<char>.Shared.Rent(s.Length);
        var kept = 0;
        // Every character is written at the next free place and only a kept one moves it on: no branch per character.
        for (var i = 0; i < s.Length; i++)
        {
            compact[kept] = s[i];
            at[kept] = i;
            kept += TextCharacters.IsWhiteSpaceOrInformationSeparator(s[i]) ? 0 : 1;
        }
        CollectionsMarshal.SetCount(offsets, kept);
        var text = new string(compact, 0, kept);
        ArrayPool<char>.Shared.Return(compact);
        return (text, offsets);
    }

    public static string CollapseWhiteSpace(string s)
    {
        var sb = new StringBuilder(s.Length);
        var space = false;
        foreach (var ch in s.Trim()) space = AppendCollapsed(sb, ch, space);
        return sb.ToString();
    }

    // The first white space of a run becomes one space, the rest add nothing; true when ch is white space.
    private static bool AppendCollapsed(StringBuilder sb, char ch, bool afterSpace)
    {
        var white = char.IsWhiteSpace(ch);
        if (!white) sb.Append(ch);
        else if (!afterSpace) sb.Append(' ');
        return white;
    }

    /// <summary>Unlike <see cref="CollapseWhiteSpace"/>, LF, the ideographic space and other Unicode spaces inside stay.</summary>
    public static string CollapseLineSpaces(string s) => LineSpaces().Replace(s.Replace(NoBreakSpace, ' '), " ").Trim();

    private const char NoBreakSpace = (char)0xA0;

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex LineSpaces();

    /// <summary>A format character is deleted so its token stays whole; a run holding a line separator becomes one LF, a statement start.</summary>
    public static string CompactNotes(string text)
    {
        var sb = new StringBuilder(text.Length);
        var run = default(NotesBlankRun);
        for (var i = 0; i < text.Length;)
        {
            var valid = Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var used) == System.Buffers.OperationStatus.Done;
            run = AppendNotes(sb, run, valid ? r : null, text, i, used);
            i += used;
        }
        return sb.ToString();
    }

    // The blanks since the last character kept; LineBreak once one of them separates lines.
    private readonly record struct NotesBlankRun(bool Open, bool LineBreak);

    // r is null for a lone surrogate, which is kept as written.
    private static NotesBlankRun AppendNotes(StringBuilder sb, NotesBlankRun run, Rune? r, string text, int at, int used)
    {
        if (r is { } format && TextCharacters.IsFormat(format)) return run;
        if (r is { } blank && TextCharacters.IsNotesBlank(blank)) return new(true, run.LineBreak || TextCharacters.IsNotesLineSeparator(blank));
        if (run.Open && sb.Length > 0) sb.Append(run.LineBreak ? '\n' : ' ');
        sb.Append(text, at, used);
        return default;
    }

    /// <summary>Blanks a span so no rule reads it while every offset stays.</summary>
    public static string Blank(int length) => new(TextCharacters.IdeographicSpace, length);
}
