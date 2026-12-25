using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.TextCleaning;

public static partial class TextSpacing
{
    public static string RemoveWhiteSpace(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    public static int[] NonWhiteSpaceBefore(string s)
    {
        var counts = new int[s.Length + 1];
        for (var i = 0; i < s.Length; i++) counts[i + 1] = counts[i] + (char.IsWhiteSpace(s[i]) ? 0 : 1);
        return counts;
    }

    public static string TrimEndFullStops(string s) => s.TrimEnd('。', '！', '？');

    public static string RemoveWhiteSpaceAndInformationSeparators(string s) =>
        string.Concat(s.Where(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)));

    public static (string Text, List<int> Offsets) RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(string s)
    {
        var offsets = new List<int>(s.Length);
        CollectionsMarshal.SetCount(offsets, s.Length);
        var at = CollectionsMarshal.AsSpan(offsets);
        var compact = ArrayPool<char>.Shared.Rent(s.Length);
        var kept = 0;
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

    private static bool AppendCollapsed(StringBuilder sb, char ch, bool afterSpace)
    {
        var white = char.IsWhiteSpace(ch);
        if (!white) sb.Append(ch);
        else if (!afterSpace) sb.Append(' ');
        return white;
    }

    public static string CollapseLineSpaces(string s) => LineSpaces().Replace(s.Replace(NoBreakSpace, ' '), " ").Trim();

    private const char NoBreakSpace = (char)0xA0;

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex LineSpaces();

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

    private readonly record struct NotesBlankRun(bool Open, bool LineBreak);

    private static NotesBlankRun AppendNotes(StringBuilder sb, NotesBlankRun run, Rune? r, string text, int at, int used)
    {
        if (r is { } format && TextCharacters.IsFormat(format)) return run;
        if (r is { } blank && TextCharacters.IsNotesBlank(blank)) return new(true, run.LineBreak || TextCharacters.IsNotesLineSeparator(blank));
        if (run.Open && sb.Length > 0) sb.Append(run.LineBreak ? '\n' : ' ');
        sb.Append(text, at, used);
        return default;
    }

    public static string Blank(int length) => new(TextCharacters.IdeographicSpace, length);
}
