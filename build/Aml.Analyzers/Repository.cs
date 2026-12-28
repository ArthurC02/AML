using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

public sealed class Repository
{
    public const string RulesFolder = "build/Aml.Analyzers/Rules/";
    public const string TestSubsetProperty = "build_property._AmlTestSubset";
    private readonly string _root;
    private readonly AnalyzerOptions _options;

    private Repository(string root, AnalyzerOptions options, Compilation compilation)
    {
        _root = root;
        _options = options;
        Compilation = compilation;
        Project = Folder(options, "ProjectDir")!.Substring(root.Length);
    }

    public string Project { get; }
    public Compilation Compilation { get; }
    public CancellationToken Cancellation { get; private set; }

    public string ProjectName => Project.Substring(Project.IndexOf('/') + 1).TrimEnd('/');
    public bool IsProduct => Project.StartsWith("src/", StringComparison.Ordinal);
    public bool IsCore => Project == "src/Aml.Core/";
    public bool IsTestSubset => string.Equals(Property(_options, TestSubsetProperty)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public static Repository? Of(AnalyzerOptions options, Compilation compilation, CancellationToken cancellationToken) =>
        Folder(options, "AmlRepositoryRoot") is { } root && Folder(options, "ProjectDir")?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true
            ? new Repository(root, options, compilation) { Cancellation = cancellationToken }
            : null;

    private static string? Property(AnalyzerOptions options, string name) =>
        options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(name, out var value) ? value : null;

    private static string? Folder(AnalyzerOptions options, string name) =>
        Property(options, "build_property." + name) is { } value && !string.IsNullOrWhiteSpace(value) ? Slashes(value).TrimEnd('/') + "/" : null;

    private static string Slashes(string path) => path.Replace('\\', '/');

    private string Relative(string path)
    {
        var full = Slashes(path);
        return full.StartsWith(_root, StringComparison.OrdinalIgnoreCase) ? full.Substring(_root.Length) : full;
    }

    public static bool IsBuildOutput(string path) =>
        path.IndexOf("/bin/", StringComparison.Ordinal) >= 0 || path.IndexOf("/obj/", StringComparison.Ordinal) >= 0;

    public IEnumerable<(string Path, SyntaxTree Tree)> Sources(string prefix) =>
        Compilation.SyntaxTrees.Select(t => (Path: Relative(t.FilePath), Tree: t))
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal) && !IsBuildOutput(f.Path))
            .OrderBy(f => f.Path, StringComparer.Ordinal);

    public IEnumerable<(string Path, SyntaxTree Tree)> Sources() => Sources(Project);

    public string Text(SyntaxTree tree) => tree.GetText(Cancellation).ToString();

    public IEnumerable<Finding> Matches(IEnumerable<(string Path, SyntaxTree Tree)> sources, Regex pattern) =>
        sources.SelectMany(s => pattern.All(CSharpText.Mask(Text(s.Tree))), (s, m) => (Place.Of(s.Tree, m.Index), $"{s.Path}: {m.Value}"));

    public IEnumerable<(string Path, AdditionalText File)> Files(string prefix, string suffix) =>
        _options.AdditionalFiles.Select(f => (Path: Relative(f.Path), File: f))
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal) && f.Path.EndsWith(suffix, StringComparison.Ordinal) && !IsBuildOutput(f.Path))
            .OrderBy(f => f.Path, StringComparer.Ordinal);

    public bool HasRules(string name) => Files(RulesFolder + name, "").Any();

    public RuleFile Rules(string name) =>
        Files(RulesFolder + name, "").Select(f => f.File.GetText(Cancellation) is { } text ? new RuleFile(f.File.Path, text) : null)
            .FirstOrDefault() is { Rows.Count: > 0 } rules
            ? rules
            : throw new RuleDataException(Location.None, $"{RulesFolder}{name} is missing or has no row: the rule's data is required");

    public IEnumerable<string> Projects(string under) =>
        Files(under, ".csproj").Select(f => f.Path.Substring(0, f.Path.LastIndexOf('/') + 1)).Distinct();

    public bool InProject(string path) => path.StartsWith(Project, StringComparison.Ordinal);

    public bool InNoProject(string path) => !Projects("src/").Any(p => path.StartsWith(p, StringComparison.Ordinal));

    public bool Missing(string path) => InProject(path) ? !Sources(path).Any(s => s.Path == path) : IsCore && InNoProject(path);

    public bool MissingFolder(string folder) => InProject(folder) ? !Sources(folder).Any() : IsCore && InNoProject(folder);

    public bool HasNamespace(string name) =>
        name.Split('.').Aggregate((INamespaceSymbol?)Compilation.Assembly.GlobalNamespace,
            (ns, part) => ns?.GetNamespaceMembers().FirstOrDefault(n => n.Name == part)) is not null;
}
