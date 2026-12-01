using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Aml.Tests.Unit.Architecture;

// Project <Using> items may not name Aml.Core.*. Every #if branch is checked, even when inactive.
// String masking is lexical: it masks interpolation holes as part of the literal, approximating nested strings.
public class CoreDirectionTests
{
    private const string Comments = """ //[^\r\n]* | /\*[\s\S]*?\*/ """;
    private const string Quoted = """" "(?:\\.|[^"\\\r\n])*" """";
    private const string Verbatim = """" @"(?:""|[^"])*" """";
    private const string Character = """ '(?:\\.|[^'\\\r\n])*' """;
    private const string Raw = """ \$*(?<quotes>"{3,})(?!")[\s\S]*?\k<quotes>(?!") """;
    private const string Hole = """ \{ (?: [^{}()[\]"'@/:] | @(?!") | /(?![/*]) | :: | (?(nested):|:(?:\\.|""|[^{}"\\])*(?=\})) """
        + """ | (?<nested>[{(\[]) | (?<-nested>[})\]]) | """ + Comments + "|" + Raw + "|" + Quoted + "|" + Verbatim
        + "|" + Character + """ )* (?(nested)(?!)) \} """;
    private static readonly Regex NonCode = new(Comments + "|" + Raw
        + """ | (?:\$@|@\$)"(?: "" | \{\{ | [^"{] | """ + Hole + """ )*" """
        + """ | \$"(?: \\. | \{\{ | [^"{\\\r\n] | """ + Hole + """ )*" | """ + Verbatim + "|" + Quoted + "|" + Character,
        RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex UnicodeEscape = new(@"\\(?:u|U0000)([0-9A-Fa-f]{4})");
    private static readonly Regex NamespaceToken = new(@"(?<![^\r\n])[ \t]*#[ \t]*(?<branch>if|elif|else|endif)\b[^\r\n]*|"
        + @"\bnamespace\s+(?<name>@?[\p{L}_]\w*(?:\s*\.\s*@?[\p{L}_]\w*)*)\s*(?<end>[;{])|[{}]");
    private static readonly HashSet<(string File, string Text)> AllowedRelativeReferences = [];

    [Theory]
    [InlineData("PublicText", "Explanation")]
    [InlineData("PublicText", "Pages")]
    [InlineData("PublicText", "Identity")]
    [InlineData("PublicText", "Retrieval")]
    [InlineData("PublicText", "Scoring")]
    [InlineData("PublicText", "Cases")]
    [InlineData("Screening.Stage", "PublicText")]
    [InlineData("Screening.Stage", "Explanation")]
    [InlineData("Normalization", "PublicText")]
    [InlineData("Normalization", "Explanation")]
    [InlineData("Normalization", "Identity")]
    [InlineData("Normalization", "Screening")]
    [InlineData("Normalization", "Cases")]
    [InlineData("Normalization", "Pages")]
    [InlineData("Identity", "Explanation")]
    [InlineData("Identity", "Scoring")]
    [InlineData("Pages", "Cases")]
    [InlineData("Pages", "Retrieval")]
    [InlineData("Pages", "Explanation")]
    [InlineData("Pages", "Scoring")]
    [InlineData("Explanation", "Ports")]
    [InlineData("Codes", "Explanation")]
    [InlineData("Codes", "PublicText")]
    public void Core_namespaces_do_not_reference_forbidden_dependencies(string source, string forbidden)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent;
        var repo = root?.FullName ?? throw new DirectoryNotFoundException("Cannot locate Aml.slnx.");
        string RelativePath(string file) => Path.GetRelativePath(repo, file).Replace(Path.DirectorySeparatorChar, '/');
        var core = new DirectoryInfo(Path.Combine(repo, "src", "Aml.Core"));
        var files = core.EnumerateFiles("*.cs").Concat(core.EnumerateDirectories().Where(d => d.Name is not ("bin" or "obj"))
            .SelectMany(d => d.EnumerateFiles("*.cs", SearchOption.AllDirectories)));
        var absolute = $@"(?:\bglobal\s*::\s*)?{Qualified($"Aml.Core.{forbidden}")}";
        const string import = @"\busing\s+(?:(?:static|unsafe)\s+)*(?:@?\w+\s*=\s*)?";
        const string member = @"\s*\.(?:\s*@?[\p{L}_]\w*)?";
        var references = new Regex($@"(?<global>\bglobal\s+)?{import}{absolute}(?:\s*;|{member})|{absolute}{member}|"
            + $@"(?<relative>(?<![\p{{L}}\p{{Nd}}_.@]){Qualified(forbidden)}{member})");
        var violations = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file.FullName);
            var escapes = new List<(int At, int Extra)>();
            var code = NonCode.Replace(text, m => Regex.Replace(m.Value, @"[^\r\n]+", part => new string(' ', part.Length)));
            code = UnicodeEscape.Replace(code, m =>
            {
                var c = (char)Convert.ToInt32(m.Groups[1].Value, 16);
                if (!char.IsAsciiLetterOrDigit(c) && c != '_') return m.Value;
                escapes.Add((m.Index, m.Length - 1));
                return c.ToString();
            });
            int OriginalIndex(int index) => escapes.Aggregate(index, (i, e) => e.At < i ? i + e.Extra : i);
            var inSource = BelongsTo(code, $"Aml.Core.{source}");
            foreach (Match match in references.Matches(code))
            {
                if (!inSource && !match.Groups["global"].Success) continue;
                var start = OriginalIndex(match.Index);
                var matched = text[start..OriginalIndex(match.Index + match.Length)].Trim();
                var path = RelativePath(file.FullName);
                if (match.Groups["relative"].Success && AllowedRelativeReferences.Contains((path, matched))) continue;
                violations.Add($"{path}:{1 + Regex.Count(text.AsSpan(0, start), @"\r\n|[\r\n]")}: {matched}");
            }
        }
        var projects = new List<string> { Path.Combine(core.FullName, "Aml.Core.csproj") };
        for (DirectoryInfo? dir = core; dir is not null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, "Directory.Build.props") is var props && File.Exists(props)) projects.Add(props);
        foreach (var project in projects)
            foreach (var item in XDocument.Load(project, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "Using"
                && e.Parent?.Name.LocalName == "ItemGroup" && e.Parent.Ancestors().All(p => p.Name.LocalName is "Project" or "Choose" or "When" or "Otherwise" or "Target")))
                if (item.Attribute("Include")?.Value.Split(';', StringSplitOptions.TrimEntries).Any(name => Regex.IsMatch(name, @"^(?:global::)?Aml\.Core\.")) == true)
                    violations.Add($"{RelativePath(project)}:{((IXmlLineInfo)item).LineNumber}: {item.ToString(SaveOptions.DisableFormatting)}");
        Assert.True(violations.Count == 0, $"Aml.Core.{source} may not reference Aml.Core.{forbidden}:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static bool BelongsTo(string code, string target)
    {
        var scopes = new Stack<(int Depth, string Name)>();
        var branches = new Stack<(int Depth, (int Depth, string Name)[] Scopes)>();
        var depth = 0;
        foreach (Match token in NamespaceToken.Matches(code))
        {
            if (token.Groups["branch"].Value is "if") { branches.Push((depth, [.. scopes.Reverse()])); continue; }
            if (token.Groups["branch"].Value is "else" or "elif") { (depth, var saved) = branches.Peek(); scopes = new(saved); continue; }
            if (token.Groups["branch"].Value is "endif") { branches.Pop(); continue; }
            if (token.Value == "{") { depth++; continue; }
            if (token.Value == "}") { if (scopes.TryPeek(out var scope) && scope.Depth == depth) scopes.Pop(); depth--; continue; }
            var name = (scopes.TryPeek(out var parent) ? parent.Name + "." : "") + Regex.Replace(token.Groups["name"].Value, @"[\s@]", "");
            if (name == target) return true;
            if (token.Groups["end"].Value == "{") scopes.Push((++depth, name));
        }
        return false;
    }

    private static string Qualified(string name) => "@?" + name.Replace(".", @"\s*\.\s*@?", StringComparison.Ordinal);
}
