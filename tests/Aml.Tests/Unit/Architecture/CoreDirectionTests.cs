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
    // Comments and literals of C# source; TextCleaningGuardTests reads its char literals.
    internal static readonly Regex NonCode = new(Comments + "|" + Raw
        + """ | (?:\$@|@\$)"(?: "" | \{\{ | [^"{] | """ + Hole + """ )*" """
        + """ | \$"(?: \\. | \{\{ | [^"{\\\r\n] | """ + Hole + """ )*" | """ + Verbatim + "|" + Quoted + "|" + Character,
        RegexOptions.IgnorePatternWhitespace);
    private static readonly Regex UnicodeEscape = new(@"\\(?:u|U0000)([0-9A-Fa-f]{4})");
    private static readonly Regex NamespaceToken = new(@"(?<![^\r\n])[ \t]*#[ \t]*(?<branch>if|elif|else|endif)\b[^\r\n]*|"
        + @"\bnamespace\s+(?<name>@?[\p{L}_]\w*(?:\s*\.\s*@?[\p{L}_]\w*)*)\s*(?<end>[;{])|[{}]");
    // Countries has a field named Codes; it is not the namespace.
    private static readonly HashSet<(string File, string Text)> AllowedRelativeReferences =
    [
        ("src/Aml.Core/Normalization/Countries.cs", "Codes.Add"),
        ("src/Aml.Core/Normalization/Countries.cs", "Codes.TryGetValue"),
        ("src/Aml.Core/Normalization/Countries.cs", "Codes.Contains"),
    ];

    // The namespaces of Aml.Core in their order: each may use only those before it (poc-delivery-plan.md#namespace-order).
    private static readonly string[] Order =
    [
        "Shared", "Normalization", "Subjects", "Retrieval", "Screening.Stage", "PublicText", "NameStatistics", "Pages", "Screening",
        "Identity", "Assessment", "Scoring", "Codes", "Cases", "Explanation", "CaseState", "Ports",
    ];

    private const string IdentifierCharacters = @"\w\p{Nl}\p{Cf}";
    private const string Identifier = $@"@?(?:[{IdentifierCharacters}]|\\(?:u[0-9A-Fa-f]{{4}}|U[0-9A-Fa-f]{{8}}))+";
    private const string KeywordStart = $@"(?<![{IdentifierCharacters}@])";
    private const string KeywordEnd = $@"(?![{IdentifierCharacters}\\])";
    private static readonly Regex LayoutToken = new(@"(?<![^\r\n])[^\S\r\n]*#[^\S\r\n]*(?<branch>if|elif|else|endif)?\b[^\r\n]*|"
        + $@"{KeywordStart}(?<keyword>namespace|using){KeywordEnd}|[{{}}()[\]]");
    // A type of the root namespace Aml.Core would be visible to every Core file by its simple name, so no file declares it.
    private static readonly Regex FileScopedCoreNamespace = new($@"\Gnamespace\s*{Qualified("Aml.Core")}(?:\s*\.\s*{Identifier})+\s*;");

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

    /// <summary>
    /// Every namespace of Aml.Core is in <see cref="Order"/> once, and each file uses only the namespaces before its own: by a
    /// using, a qualified name (Aml.Core.X.Type, Core.X.Type, or X.Type from inside Aml.Core), or, in a nested namespace, a type of its
    /// parent named without either.
    /// </summary>
    [Fact]
    public void Core_namespaces_use_only_the_namespaces_before_them()
    {
        var namespaces = typeof(Aml.Core.Codes.CodeCatalog).Assembly.GetTypes().Select(t => t.Namespace).OfType<string>()
            .Where(n => n.StartsWith("Aml.Core.", StringComparison.Ordinal)).Select(n => n["Aml.Core.".Length..]).Distinct();
        Assert.Equal(Order.Order(StringComparer.Ordinal), namespaces.Order(StringComparer.Ordinal));
        var violations = Order.SelectMany((source, i) => References(source, Order.Skip(i + 1))).Concat(ParentLookups()).Concat(ProjectUsings()).ToList();
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    // Stricter than the order: pairs the order allows but the design keeps apart.
    [Theory]
    [InlineData("PublicText", "Retrieval")]
    [InlineData("Pages", "Retrieval")]
    [InlineData("Pages", "Subjects")]
    public void Core_namespaces_do_not_reference_forbidden_dependencies(string source, string forbidden)
    {
        var violations = References(source, [forbidden]).Concat(ProjectUsings()).ToList();
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    private sealed record CoreSource(string Path, string Text, string Code, List<(int At, int Extra)> Escapes)
    {
        public int OriginalIndex(int index) => Escapes.Aggregate(index, (i, e) => e.At < i ? i + e.Extra : i);
        public int Line(int index) => 1 + Regex.Count(Text.AsSpan(0, index), @"\r\n|[\r\n]");
    }

    // Every Core file, its code with comments and literals masked and identifier escapes decoded, read once.
    private static readonly Lazy<CoreSource[]> Sources = new(() =>
    {
        var repo = RepositoryRoot();
        return [.. CoreFiles(new DirectoryInfo(Path.Combine(repo, "src", "Aml.Core"))).Select(file =>
        {
            var text = File.ReadAllText(file.FullName);
            var escapes = new List<(int At, int Extra)>();
            var code = UnicodeEscape.Replace(MaskNonCode(text), m =>
            {
                var c = (char)Convert.ToInt32(m.Groups[1].Value, 16);
                if (!char.IsAsciiLetterOrDigit(c) && c != '_') return m.Value;
                escapes.Add((m.Index, m.Length - 1));
                return c.ToString();
            });
            return new CoreSource(Path.GetRelativePath(repo, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), text, code, escapes);
        })];
    });

    private static List<string> References(string source, IEnumerable<string> forbidden)
    {
        const string import = @"\busing\s+(?:(?:static|unsafe)\s+)*(?:@?\w+\s*=\s*)?";
        const string member = @"\s*\.(?:\s*@?[\p{L}_]\w*)?";
        var patterns = forbidden.Select(name =>
        {
            // Aml.Core.Screening.Stage is its own namespace, not a reference to Aml.Core.Screening.
            var children = Order.Where(n => n.StartsWith(name + ".", StringComparison.Ordinal)).Select(n => Qualified(n[(name.Length + 1)..])).ToList();
            var notChild = children.Count == 0 ? "" : $@"(?!\s*\.\s*(?:{string.Join('|', children)})\b)";
            // Aml.Core.X, global::Aml.Core.X, or Core.X, which inside any Aml.* namespace resolves to Aml.Core.X.
            var absolute = $@"(?:\bglobal\s*::\s*@?Aml\s*\.\s*|(?<![\p{{L}}\p{{Nd}}_.@:])(?:@?Aml\s*\.\s*)?){Qualified($"Core.{name}")}{notChild}";
            return (Name: name, Pattern: new Regex($@"(?<global>\bglobal\s+)?{import}{absolute}(?:\s*;|{member})|{absolute}{member}|"
                + $@"(?<relative>(?<![\p{{L}}\p{{Nd}}_.@]){Qualified(name)}{notChild}{member})"));
        }).ToList();
        var violations = new List<string>();
        foreach (var file in Sources.Value)
        {
            var inSource = BelongsTo(file.Code, $"Aml.Core.{source}");
            if (!inSource && !file.Code.Contains("global", StringComparison.Ordinal)) continue;
            foreach (var (name, pattern) in patterns)
                foreach (Match match in pattern.Matches(file.Code))
                {
                    if (!inSource && !match.Groups["global"].Success) continue;
                    var start = file.OriginalIndex(match.Index);
                    var matched = file.Text[start..file.OriginalIndex(match.Index + match.Length)].Trim();
                    if (match.Groups["relative"].Success && AllowedRelativeReferences.Contains((file.Path, matched))) continue;
                    violations.Add($"{file.Path}:{file.Line(start)}: Aml.Core.{source} may not use Aml.Core.{name}: {matched}");
                }
        }
        return violations;
    }

    // A nested namespace sees its parent's types by their simple names; where the parent comes later, naming one is a reference.
    private static IEnumerable<string> ParentLookups()
    {
        var types = typeof(Aml.Core.Codes.CodeCatalog).Assembly.GetTypes().Where(t => !t.IsNested && t.Namespace is not null && !t.Name.Contains('<'))
            .ToLookup(t => t.Namespace!, t => Regex.Escape(t.Name.Split('`')[0]));
        foreach (var (nested, i) in Order.Select((n, i) => (n, i)))
        {
            var dot = nested.LastIndexOf('.');
            if (dot < 0 || Array.IndexOf(Order, nested[..dot]) < i) continue;
            var parent = nested[..dot];
            var names = new Regex($@"(?<![\w.@])(?:{string.Join('|', types[$"Aml.Core.{parent}"].Distinct())})\b");
            foreach (var file in Sources.Value.Where(f => BelongsTo(f.Code, $"Aml.Core.{nested}")))
                foreach (Match m in names.Matches(file.Code))
                    yield return $"{file.Path}:{file.Line(file.OriginalIndex(m.Index))}: Aml.Core.{nested} may not use Aml.Core.{parent}: {m.Value}";
        }
    }

    // Project <Using> items may not name Aml.Core.* at all.
    private static IEnumerable<string> ProjectUsings()
    {
        var repo = RepositoryRoot();
        var core = new DirectoryInfo(Path.Combine(repo, "src", "Aml.Core"));
        var projects = new List<string> { Path.Combine(core.FullName, "Aml.Core.csproj") };
        for (DirectoryInfo? dir = core; dir is not null; dir = dir.Parent)
            if (Path.Combine(dir.FullName, "Directory.Build.props") is var props && File.Exists(props)) projects.Add(props);
        foreach (var project in projects)
            foreach (var item in XDocument.Load(project, LoadOptions.SetLineInfo).Descendants().Where(e => e.Name.LocalName == "Using"
                && e.Parent?.Name.LocalName == "ItemGroup" && e.Parent.Ancestors().All(p => p.Name.LocalName is "Project" or "Choose" or "When" or "Otherwise" or "Target")))
                if (item.Attribute("Include")?.Value.Split(';', StringSplitOptions.TrimEntries).Any(name => Regex.IsMatch(name, @"^(?:global::)?Aml\.Core\.")) == true)
                    yield return $"{Path.GetRelativePath(repo, project).Replace(Path.DirectorySeparatorChar, '/')}:{((IXmlLineInfo)item).LineNumber}: {item.ToString(SaveOptions.DisableFormatting)}";
    }

    internal static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent;
        return root?.FullName ?? throw new DirectoryNotFoundException("Cannot locate Aml.slnx.");
    }

    private static IEnumerable<FileInfo> CoreFiles(DirectoryInfo core) =>
        core.EnumerateFiles("*.cs").Concat(core.EnumerateDirectories().Where(d => d.Name is not ("bin" or "obj"))
            .SelectMany(d => d.EnumerateFiles("*.cs", SearchOption.AllDirectories)));

    internal static string MaskNonCode(string text) =>
        NonCode.Replace(text, m => Regex.Replace(m.Value, @"[^\r\n]+", part => new string(' ', part.Length)));

    private static string? CoreLayoutViolation(string code)
    {
        const string namespaceError = "expected exactly one file-scoped Aml.Core.<Name> namespace.";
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
