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

    private const string IdentifierCharacters = @"\w\p{Nl}\p{Cf}";
    private const string Identifier = $@"@?(?:[{IdentifierCharacters}]|\\(?:u[0-9A-Fa-f]{{4}}|U[0-9A-Fa-f]{{8}}))+";
    private const string KeywordStart = $@"(?<![{IdentifierCharacters}@])";
    private const string KeywordEnd = $@"(?![{IdentifierCharacters}\\])";
    private static readonly Regex LayoutToken = new(@"(?<![^\r\n])[^\S\r\n]*#[^\S\r\n]*(?<branch>if|elif|else|endif)?\b[^\r\n]*|"
        + $@"{KeywordStart}(?<keyword>namespace|using){KeywordEnd}|[{{}}()[\]]");
    private static readonly Regex FileScopedCoreNamespace = new($@"\Gnamespace\s*{Qualified("Aml.Core")}(?:\s*\.\s*{Identifier})*\s*;");

    [Fact]
    public void Core_files_have_one_file_scoped_namespace_and_no_imports_inside_it()
    {
        var repo = RepositoryRoot();
        var core = new DirectoryInfo(Path.Combine(repo, "src", "Aml.Core"));
        var violations = new List<string>();
        foreach (var file in CoreFiles(core))
        {
            var code = MaskNonCode(File.ReadAllText(file.FullName));
            if (CoreLayoutViolation(code) is { } violation)
                violations.Add($"{Path.GetRelativePath(repo, file.FullName)}: {violation}");
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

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
    [InlineData("Normalization", "Retrieval")]
    [InlineData("Normalization", "Scoring")]
    [InlineData("Normalization", "Ports")]
    [InlineData("Identity", "Explanation")]
    [InlineData("Identity", "Scoring")]
    [InlineData("Pages", "Cases")]
    [InlineData("Pages", "Identity")]
    [InlineData("Pages", "Retrieval")]
    [InlineData("Pages", "Explanation")]
    [InlineData("Pages", "Scoring")]
    [InlineData("Pages", "Subjects")]
    [InlineData("Explanation", "Ports")]
    [InlineData("Codes", "Explanation")]
    [InlineData("Codes", "PublicText")]
    [InlineData("Codes", "Cases")]
    [InlineData("Shared", "Normalization")]
    [InlineData("Retrieval", "Identity")]
    public void Core_namespaces_do_not_reference_forbidden_dependencies(string source, string forbidden)
    {
        var repo = RepositoryRoot();
        string RelativePath(string file) => Path.GetRelativePath(repo, file).Replace(Path.DirectorySeparatorChar, '/');
        var core = new DirectoryInfo(Path.Combine(repo, "src", "Aml.Core"));
        var absolute = $@"(?:\bglobal\s*::\s*)?{Qualified($"Aml.Core.{forbidden}")}";
        const string import = @"\busing\s+(?:(?:static|unsafe)\s+)*(?:@?\w+\s*=\s*)?";
        const string member = @"\s*\.(?:\s*@?[\p{L}_]\w*)?";
        var references = new Regex($@"(?<global>\bglobal\s+)?{import}{absolute}(?:\s*;|{member})|{absolute}{member}|"
            + $@"(?<relative>(?<![\p{{L}}\p{{Nd}}_.@]){Qualified(forbidden)}{member})");
        var violations = new List<string>();
        foreach (var file in CoreFiles(core))
        {
            var text = File.ReadAllText(file.FullName);
            var escapes = new List<(int At, int Extra)>();
            var code = MaskNonCode(text);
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

    private static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent;
        return root?.FullName ?? throw new DirectoryNotFoundException("Cannot locate Aml.slnx.");
    }

    private static IEnumerable<FileInfo> CoreFiles(DirectoryInfo core) =>
        core.EnumerateFiles("*.cs").Concat(core.EnumerateDirectories().Where(d => d.Name is not ("bin" or "obj"))
            .SelectMany(d => d.EnumerateFiles("*.cs", SearchOption.AllDirectories)));

    private static string MaskNonCode(string text) =>
        NonCode.Replace(text, m => Regex.Replace(m.Value, @"[^\r\n]+", part => new string(' ', part.Length)));

    private static string? CoreLayoutViolation(string code)
    {
        const string namespaceError = "expected exactly one file-scoped Aml.Core namespace.";
        var seenNamespace = false;
        var depth = 0;
        // Check each branch from the same depth and preserve the shallowest path after the join.
        var branches = new Stack<(int Start, int Min, bool HasElse)>();
        foreach (Match token in LayoutToken.Matches(code))
        {
            var branch = token.Groups["branch"].Value;
            if (branch == "if") { branches.Push((depth, int.MaxValue, false)); continue; }
            if (branch is "elif" or "else")
            {
                var previous = branches.Pop();
                branches.Push((previous.Start, Math.Min(previous.Min, depth), branch == "else"));
                depth = previous.Start;
                continue;
            }
            if (branch == "endif")
            {
                var previous = branches.Pop();
                depth = Math.Min(depth, previous.Min);
                if (!previous.HasElse) depth = Math.Min(depth, previous.Start);
                continue;
            }
            if (token.Value is "{" or "(" or "[") { depth++; continue; }
            if (token.Value is "}" or ")" or "]") { depth--; continue; }
            if (depth != 0) continue;
            var keyword = token.Groups["keyword"].Value;
            if (keyword == "namespace")
            {
                if (seenNamespace || !FileScopedCoreNamespace.IsMatch(code, token.Index)) return namespaceError;
                seenNamespace = true;
            }
            // Inside a member body, using can be a resource statement; at file scope it is an import.
            if (keyword == "using" && seenNamespace) return "using directives must precede the namespace.";
        }
        return seenNamespace ? null : namespaceError;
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
