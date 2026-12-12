using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

/// <summary>The repository as one compilation sees it (Directory.Build.props): its root, the project's folder, the source
/// files under a path, and the rule files under build/Aml.Analyzers/Rules. Paths are relative to the root, with '/'.</summary>
public sealed class Repository
{
    public const string RulesFolder = "build/Aml.Analyzers/Rules/";
    public const string TestSubsetProperty = "build_property._AmlTestSubset";
    private readonly string _root;
    private readonly Compilation _compilation;
    private readonly ImmutableArray<AdditionalText> _files;
    private readonly CancellationToken _cancellationToken;
    private HashSet<string>? _names;

    private Repository(string root, string project, Compilation compilation, ImmutableArray<AdditionalText> files, CancellationToken cancellationToken)
    {
        _root = root;
        Project = project;
        _compilation = compilation;
        _files = files;
        _cancellationToken = cancellationToken;
    }

    public string Project { get; }

    public bool InProject(string path) => path.StartsWith(Project, StringComparison.Ordinal);

    public bool IsProduct => Project.StartsWith("src/", StringComparison.Ordinal);

    public bool IsCore => Project == CoreLayoutAnalyzer.Core;

    public static Repository? Of(CompilationAnalysisContext context) => Of(context.Options, context.Compilation, context.CancellationToken);

    public static Repository? Of(AnalyzerOptions analyzerOptions, Compilation compilation, CancellationToken cancellationToken)
    {
        var options = analyzerOptions.AnalyzerConfigOptionsProvider.GlobalOptions;
        if (!options.TryGetValue("build_property.AmlRepositoryRoot", out var root) || string.IsNullOrWhiteSpace(root)
            || !options.TryGetValue("build_property.ProjectDir", out var project) || string.IsNullOrWhiteSpace(project))
            return null;
        root = Slashes(root).TrimEnd('/') + "/";
        project = Slashes(project).TrimEnd('/') + "/";
        if (!project.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;
        return new Repository(root, project.Substring(root.Length), compilation, analyzerOptions.AdditionalFiles, cancellationToken);
    }

    /// <summary>A subset build of the test project, as Aml.Tests.csproj alone decides it: no whole-project count judges its tests.</summary>
    public static bool IsTestSubset(AnalyzerOptions analyzerOptions) =>
        analyzerOptions.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue(TestSubsetProperty, out var value)
        && string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    public string Relative(string path)
    {
        var full = Slashes(path);
        return full.StartsWith(_root, StringComparison.OrdinalIgnoreCase) ? full.Substring(_root.Length) : full;
    }

    public IEnumerable<(string Path, SyntaxTree Tree)> Sources(string prefix) =>
        _compilation.SyntaxTrees.Select(t => (Path: Relative(t.FilePath), Tree: t))
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal) && !IsBuildOutput(f.Path))
            .OrderBy(f => f.Path, StringComparer.Ordinal);

    public static bool IsBuildOutput(string path) =>
        path.IndexOf("/bin/", StringComparison.Ordinal) >= 0 || path.IndexOf("/obj/", StringComparison.Ordinal) >= 0;

    public IEnumerable<(string Path, AdditionalText File)> Files(string prefix, string suffix) =>
        _files.Select(f => (Path: Relative(f.Path), File: f))
            .Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal) && f.Path.EndsWith(suffix, StringComparison.Ordinal) && !IsBuildOutput(f.Path))
            .OrderBy(f => f.Path, StringComparer.Ordinal);

    /// <summary>A rule's data file; missing or without a row, it is an error where the rule applies, never a silent pass.</summary>
    public RuleFile Rules(string name) =>
        Files(RulesFolder + name, "").Select(f => f.File.GetText(_cancellationToken) is { } text ? new RuleFile(f.File.Path, text) : null)
            .FirstOrDefault() is { Rows.Count: > 0 } rules
            ? rules
            : throw new RuleDataException(Location.None, $"{RulesFolder}{name} is missing or has no row: the rule's data is required");

    public IEnumerable<string> Projects(string under) =>
        Files(under, ".csproj").Select(f => f.Path.Substring(0, f.Path.LastIndexOf('/') + 1)).Distinct();

    public IEnumerable<string> SourceProjects() => Projects("src/");

    /// <summary>A rule row naming a file of this project that is not compiled, or, read in Aml.Core, of no source project.</summary>
    public bool Missing(string path, ISet<string> compiled) =>
        InProject(path) ? !compiled.Contains(path) : IsCore && !SourceProjects().Any(p => path.StartsWith(p, StringComparison.Ordinal));

    /// <summary>A rule row naming a folder of this project without a compiled file, or, read in Aml.Core, of no source project.</summary>
    public bool MissingFolder(string folder) =>
        InProject(folder) ? !Sources(folder).Any() : IsCore && !SourceProjects().Any(p => folder.StartsWith(p, StringComparison.Ordinal));

    public bool HasNamespace(string name) =>
        name.Split('.').Aggregate((INamespaceSymbol?)_compilation.Assembly.GlobalNamespace,
            (ns, part) => ns?.GetNamespaceMembers().FirstOrDefault(n => n.Name == part)) is not null;

    /// <summary>Every name the compilation declares: namespace segments, types (nested ones too) and members.</summary>
    public bool Declares(string name) => (_names ??= Names(_compilation.Assembly.GlobalNamespace)).Contains(name);

    private static HashSet<string> Names(INamespaceSymbol root)
    {
        var names = new HashSet<string>(TestClasses.AllTypes(root).SelectMany(t => t.MemberNames.Prepend(t.Name)), StringComparer.Ordinal);
        var namespaces = new Stack<INamespaceSymbol>([root]);
        while (namespaces.Count > 0)
        {
            var ns = namespaces.Pop();
            names.Add(ns.Name);
            foreach (var child in ns.GetNamespaceMembers()) namespaces.Push(child);
        }
        return names;
    }

    private static string Slashes(string path) => path.Replace('\\', '/');
}

/// <summary>A rule's data: one row a line, blank lines and lines starting with # skipped.</summary>
public sealed class RuleFile
{
    private readonly string _path;
    private readonly SourceText _text;

    public RuleFile(string path, SourceText text)
    {
        _path = path;
        _text = text;
        Rows = text.Lines.Select(l => new RuleRow(l.LineNumber, l.Span, text.ToString(l.Span).Trim()))
            .Where(r => r.Text.Length > 0 && r.Text[0] != '#').ToList();
    }

    public IReadOnlyList<RuleRow> Rows { get; }

    /// <summary>The rows starting with the key and a space, each with the text after it.</summary>
    public IEnumerable<(RuleRow Row, string Value)> Keyed(string key) =>
        Rows.Where(r => r.Text.StartsWith(key + " ", StringComparison.Ordinal)).Select(r => (r, r.Text.Substring(key.Length + 1).Trim()));

    public IEnumerable<string> Values(string key) => Keyed(key).Select(k => k.Value);

    /// <summary>The value of the one row with the key: a missing or a second row is an error of the data.</summary>
    public (RuleRow Row, string Value) One(string key)
    {
        var rows = Keyed(key).ToList();
        if (rows.Count == 0) throw Error(Start, $"no \"{key}\" row");
        if (rows.Count > 1) throw Error(At(rows[1].Row), $"a second \"{key}\" row");
        return rows[0];
    }

    /// <summary>A row's value cut at the first separator, both parts non-empty.</summary>
    public (string Before, string After) Split(RuleRow row, string value, string separator)
    {
        var at = value.IndexOf(separator, StringComparison.Ordinal);
        if (at <= 0 || at + separator.Length >= value.Length) throw Error(At(row), $"expected \"…{separator}…\": {row.Text}");
        return (value.Substring(0, at), value.Substring(at + separator.Length).Trim());
    }

    /// <summary>A row's fields, exactly as many as the rule reads.</summary>
    public string[] Fields(RuleRow row, int count) =>
        row.Fields is { } fields && fields.Length == count ? fields : throw Error(At(row), $"expected {count} fields: {row.Text}");

    public void AllFields(int count)
    {
        foreach (var row in Rows) Fields(row, count);
    }

    public int Number(RuleRow row, string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Error(At(row), $"expected a number, not \"{value}\"");

    /// <summary>Every row starts with one of the keys: a row of no key would read as nothing.</summary>
    public void OnlyKeys(params string[] keys)
    {
        if (Rows.FirstOrDefault(r => !keys.Contains(r.Fields[0]) || r.Fields.Length < 2) is { } row)
            throw Error(At(row), $"a row of no known key ({string.Join(", ", keys)}) or without a value: {row.Text}");
    }

    /// <summary>Two rows with the same key text.</summary>
    public void Distinct(IEnumerable<RuleRow> rows, Func<RuleRow, string> key)
    {
        if (rows.GroupBy(key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw Error(At(twice.ElementAt(1)), $"a second row for {twice.Key}");
    }

    public RuleDataException Error(Location location, string message) => new(location, $"{Path.GetFileName(_path)}: {message}");

    public Location At(RuleRow row) => Location.Create(_path, row.Span, _text.Lines.GetLinePositionSpan(row.Span));

    public Location Start => Location.Create(_path, new TextSpan(0, 0), new LinePositionSpan(default, default));
}

public sealed class RuleRow(int line, TextSpan span, string text)
{
    public int Line { get; } = line;
    public TextSpan Span { get; } = span;
    public string Text { get; } = text;
    public string[] Fields => Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Rule data that cannot be read as the rule needs it, reported at its row instead of failing the analyzer.</summary>
public sealed class RuleDataException(Location location, string message) : Exception(message)
{
    public Location Location { get; } = location;
}

internal static class Report
{
    // NotConfigurable: no #pragma, .editorconfig severity or NoWarn turns a rule off. The compiler still honours a
    // suppression attribute; RepositoryFilesTests allows only those of build-switches.txt.
    public static DiagnosticDescriptor Rule(string id, string title) =>
        new(id, title, "{0}", "Design", DiagnosticSeverity.Error, isEnabledByDefault: true,
            customTags: [WellKnownDiagnosticTags.CompilationEnd, WellKnownDiagnosticTags.NotConfigurable]);

    /// <summary>
    /// The rule in a project with the repository's properties (without them AML0019 reports): a data error at its row, any
    /// other failure as the rule's error at the project, never a silent pass or an analyzer crash.
    /// </summary>
    public static Action<CompilationAnalysisContext> Guarded(DiagnosticDescriptor rule, Action<CompilationAnalysisContext, Repository> analyze) =>
        context =>
        {
            if (Repository.Of(context) is not { } repo) return;
            try { analyze(context, repo); }
            catch (RuleDataException e) { context.At(rule, e.Location, e.Message); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                context.At(rule, Location.None, $"the rule failed on its data: {e.GetType().Name}: {e.Message}");
            }
        };

    public static void At(this CompilationAnalysisContext context, DiagnosticDescriptor rule, Location location, string message) =>
        context.ReportDiagnostic(Diagnostic.Create(rule, location, message));

    public static Location At(SyntaxTree tree, int index) => Location.Create(tree, new TextSpan(index, 0));

    public static Location At(AdditionalText file, SourceText text, int index) =>
        Location.Create(file.Path, new TextSpan(index, 0), text.Lines.GetLinePositionSpan(new TextSpan(index, 0)));
}
