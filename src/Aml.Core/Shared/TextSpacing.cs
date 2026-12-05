using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Core.Shared;

/// <summary>
/// Text cleaning, the white-space operations (extraction-and-normalization.md#text-cleaning): removing, collapsing and
/// blanking. Each names the white space it reads (<see cref="TextCharacters"/>); the sets differ today and are kept apart.
/// </summary>
public static partial class TextSpacing
{
    /// <summary>
    /// Every char.IsWhiteSpace character (the set of regex \s) removed. Changes length. StageText.Compact (ruling forms),
    /// StageVote (a quote found in the news), NewsModelReading (a judgment's 主文), NewsIdentifiers (the clause before a
    /// name), MainText (a court table's header cells).
    /// </summary>
    public static string RemoveWhiteSpace(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// Every <see cref="TextCharacters.IsWhiteSpaceOrInformationSeparator"/> character removed: <see cref="RemoveWhiteSpace"/>
    /// and U+001C..U+001F. Changes length. SecondLook (a quote grounded in the text).
    /// </summary>
    public static string RemoveWhiteSpaceAndInformationSeparators(string s) =>
        string.Concat(s.Where(c => !TextCharacters.IsWhiteSpaceOrInformationSeparator(c)));

    /// <summary>
    /// <see cref="RemoveWhiteSpaceAndInformationSeparators"/>, with the index in <paramref name="s"/> of each character kept,
    /// so a match in the compacted text maps back to the text as written. SecondLook.
    /// </summary>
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

    /// <summary>
    /// Every run of char.IsWhiteSpace characters (line breaks among them) becomes one space; the ends are trimmed. Changes
    /// length. HtmlExport (a cell or line of a supplied page), PublishedDates (a short label of a web page), Countries.
    /// </summary>
    public static string CollapseWhiteSpace(string s)
    {
        var sb = new StringBuilder(s.Length);
        var space = false;
        foreach (var ch in s.Trim())
        {
            if (char.IsWhiteSpace(ch)) { if (!space) sb.Append(' '); space = true; }
            else { sb.Append(ch); space = false; }
        }
        return sb.ToString();
    }

    /// <summary>
    /// A no-break space U+00A0 read as a space, every run of space, tab, CR, FF or VT becomes one space, and the ends are
    /// trimmed (char.IsWhiteSpace). Unlike <see cref="CollapseWhiteSpace"/> it leaves LF, the ideographic space and the other
    /// Unicode spaces inside the text. Changes length. MainText (one line of a fetched page and its title).
    /// </summary>
    public static string CollapseLineSpaces(string s) => LineSpaces().Replace(s.Replace(NoBreakSpace, ' '), " ").Trim();

    private const char NoBreakSpace = (char)0xA0;

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex LineSpaces();

    /// <summary>
    /// The notes field as stored: every run of white space or control characters (<see cref="TextCharacters.IsNotesBlank"/>:
    /// spaces, tabs, ideographic and no-break spaces, line separators) becomes one space, or one LF when the run holds a line
    /// separator (<see cref="TextCharacters.IsNotesLineSeparator"/>); the ends are trimmed. A character that occupies no
    /// space (<see cref="TextCharacters.IsFormat"/>) is deleted, so the token it sits in stays whole (a word joiner inside 1950
    /// still leaves 1950). One line break is kept because it is the only sign that a new statement may start (the birth
    /// reading's line starts read it). A lone surrogate is kept as written. Changes length. TxtCaseReader (Profile notes).
    /// </summary>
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

    /// <summary>
    /// <paramref name="length"/> ideographic spaces: what blanks a span (quoted speech, a prosecutor's request, an innocent
    /// compound) so no rule reads it while every offset stays. Keeps length. NewsDigest.
    /// </summary>
    public static string Blank(int length) => new(TextCharacters.IdeographicSpace, length);
}
