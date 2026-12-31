using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel.TextCleaning;

public static partial class TextSpacing
{
    private const char NoBreakSpace = (char)0xA0;
    private const char NoGap = '\0';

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
        var compact = new char[s.Length];
        var offsets = new List<int>(s.Length);
        var kept = 0;
        CollectionsMarshal.SetCount(offsets, s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            compact[kept] = s[i];
            offsets[kept] = i;
            kept += TextCharacters.IsWhiteSpaceOrInformationSeparator(s[i]) ? 0 : 1;
        }
        CollectionsMarshal.SetCount(offsets, kept);
        return (new string(compact, 0, kept), offsets);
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

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex LineSpaces();

    public static string CompactNotes(string text)
    {
        var sb = new StringBuilder(text.Length);
        var gap = NoGap;
        var read = 0;
        while (read < text.Length) read += AppendCharacter(sb, ref gap, text.AsSpan(read));
        return sb.ToString();
    }

    private static int AppendCharacter(StringBuilder sb, ref char gap, ReadOnlySpan<char> rest)
    {
        Rune.DecodeFromUtf16(rest, out var r, out var length);
        if (TextCharacters.IsFormat(r)) return length;
        if (TextCharacters.IsNotesBlank(r))
        {
            gap = gap == '\n' || TextCharacters.IsNotesLineSeparator(r) ? '\n' : ' ';
            return length;
        }
        if (gap != NoGap && sb.Length > 0) sb.Append(gap);
        sb.Append(rest[..length]);
        gap = NoGap;
        return length;
    }

    public static string Blank(int length) => new(TextCharacters.IdeographicSpace, length);

    public static string Blank(string text, Regex words) => words.Replace(text, m => Blank(m.Length));
}
