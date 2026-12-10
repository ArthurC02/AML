using System.Text.RegularExpressions;

namespace Aml.Analyzers;

/// <summary>
/// C# source read as text, comments and literals masked to spaces (line breaks kept), as the rules were first written. The
/// masking is lexical: it masks interpolation holes as part of the literal, approximating nested strings.
/// </summary>
public static class CSharpText
{
    private const string Comments = """ //[^\r\n]* | /\*[\s\S]*?\*/ """;
    private const string Quoted = """" "(?:\\.|[^"\\\r\n])*" """";
    private const string Verbatim = """" @"(?:""|[^"])*" """";
    private const string Character = """ '(?:\\.|[^'\\\r\n])*' """;
    private const string Raw = """ \$*(?<quotes>"{3,})(?!")[\s\S]*?\k<quotes>(?!") """;
    private const string Hole = """ \{ (?: [^{}()[\]"'@/:] | @(?!") | /(?![/*]) | :: | (?(nested):|:(?:\\.|""|[^{}"\\])*(?=\})) """
        + """ | (?<nested>[{(\[]) | (?<-nested>[})\]]) | """ + Comments + "|" + Raw + "|" + Quoted + "|" + Verbatim
        + "|" + Character + """ )* (?(nested)(?!)) \} """;

    public static readonly Regex NonCode = new(Comments + "|" + Raw
        + """ | (?:\$@|@\$)"(?: "" | \{\{ | [^"{] | """ + Hole + """ )*" """
        + """ | \$"(?: \\. | \{\{ | [^"{\\\r\n] | """ + Hole + """ )*" | """ + Verbatim + "|" + Quoted + "|" + Character,
        RegexOptions.IgnorePatternWhitespace);

    private static readonly Regex LinePart = new(@"[^\r\n]+");
    private static readonly Regex InterpolationHole = new(@"\{((?:[^{}]|\{[^{}]*\})*)\}");

    public static string Mask(string text) => NonCode.Replace(text, m => LinePart.Replace(m.Value, part => new string(' ', part.Length)));

    /// <summary>
    /// The text masked, but each hole of an interpolated string put back (itself masked) at its place: a hole is code. Escaped
    /// {{ }} are not holes; a raw string with $$ is read as one $.
    /// </summary>
    public static string MaskKeepingHoles(string text)
    {
        var code = Mask(text).ToCharArray();
        foreach (Match literal in NonCode.Matches(text))
        {
            if (!literal.Value.StartsWith("$", System.StringComparison.Ordinal) && !literal.Value.StartsWith("@$", System.StringComparison.Ordinal)) continue;
            var body = literal.Value.Replace("{{", "  ").Replace("}}", "  ");
            foreach (Match hole in InterpolationHole.Matches(body))
                Mask(hole.Groups[1].Value).CopyTo(0, code, literal.Index + hole.Groups[1].Index, hole.Groups[1].Length);
        }
        return new string(code);
    }

    public static int Line(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index; i++)
            if (text[i] == '\n') line++;
        return line;
    }

    public static string LineText(string text, int index)
    {
        var start = index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        var end = text.IndexOf('\n', index);
        return text.Substring(start, (end < 0 ? text.Length : end) - start).Trim();
    }
}
