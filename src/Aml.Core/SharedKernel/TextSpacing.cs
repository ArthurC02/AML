using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Core.SharedKernel;

/// <summary>The white-space operations, each with its users (extraction-and-normalization.md#text-cleaning).</summary>
public static partial class TextSpacing
{
    public static string RemoveWhiteSpace(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    public static string RemoveWhiteSpaceAndInformationSeparators(string s) =>
        string.Concat(s.Where(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)));

    /// <summary>Offsets: the index in <paramref name="s"/> of each character kept, so a match maps back to the text as written.</summary>
    public static (string Text, List<int> Offsets) RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(string s)
    {
        var compact = new StringBuilder(s.Length);
        var offsets = new List<int>(s.Length);
        for (var i = 0; i < s.Length; i++)
            if (!TextCharacters.IsWhiteSpaceOrInformationSeparator(s[i]))
            {
                compact.Append(s[i]);
                offsets.Add(i);
            }
        return (compact.ToString(), offsets);
    }

    public static string CollapseWhiteSpace(string s)
    {
        var sb = new StringBuilder(s.Length);
        var space = false;
        foreach (var ch in s.Trim())
        {
            var white = char.IsWhiteSpace(ch);
            if (!white) sb.Append(ch);
            else if (!space) sb.Append(' ');
            space = white;
        }
        return sb.ToString();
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
        var (inRun, lineBreak) = (false, false);
        for (var i = 0; i < text.Length;)
        {
            var valid = Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out var used) == System.Buffers.OperationStatus.Done;
            var at = i;
            i += used;
            if (valid && TextCharacters.IsFormat(r)) continue;
            if (valid && TextCharacters.IsNotesBlank(r))
            {
                (inRun, lineBreak) = (true, lineBreak || TextCharacters.IsNotesLineSeparator(r));
                continue;
            }
            if (inRun && sb.Length > 0) sb.Append(lineBreak ? '\n' : ' ');
            (inRun, lineBreak) = (false, false);
            sb.Append(text, at, used);
        }
        return sb.ToString();
    }

    /// <summary>Blanks a span so no rule reads it while every offset stays.</summary>
    public static string Blank(int length) => new(TextCharacters.IdeographicSpace, length);
}
