using System.Text.RegularExpressions;

namespace Aml.Analyzers;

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

    public static IEnumerable<Match> All(this Regex pattern, string text) => pattern.Matches(text).Cast<Match>();

    public static string Mask(string text) => NonCode.Replace(text, m => LinePart.Replace(m.Value, part => new string(' ', part.Length)));

    public static string MaskKeepingHoles(string text)
    {
        var code = Mask(text).ToCharArray();
        var holes = NonCode.All(text).Where(m => m.Value.StartsWith("$", StringComparison.Ordinal) || m.Value.StartsWith("@$", StringComparison.Ordinal))
            .SelectMany(m => InterpolationHole.All(m.Value.Replace("{{", "  ").Replace("}}", "  ")), (m, hole) => (hole.Groups[1].Value, At: m.Index + hole.Groups[1].Index));
        foreach (var (hole, at) in holes) Mask(hole).CopyTo(0, code, at, hole.Length);
        return new string(code);
    }

    public static string LineText(string text, int index)
    {
        var start = index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        var end = text.IndexOf('\n', index);
        return text.Substring(start, (end < 0 ? text.Length : end) - start).Trim();
    }
}
