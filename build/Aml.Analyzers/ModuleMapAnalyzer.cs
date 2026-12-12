using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0018: which test module a changed path runs (harness/test.ps1 -Changed). A product folder src/&lt;project&gt;/&lt;Context&gt;/
/// runs its Context's module; harness/test-modules.txt holds the rest, a path prefix and its modules or "all" a line, where a
/// "*" segment matches any one segment and the longest match wins. Every other product folder falls under a line, every
/// module a line names is a module of test-layout.txt with tests (not checked in a subset build), and every src/ line matches a
/// product file. Read in the
/// test project, which is given the product files by Directory.Build.props (AmlProductFiles).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleMapAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0018";
    public const string MapFile = "harness/test-modules.txt";
    public const string All = "all";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Module map");
    private static readonly char[] Slash = ['/'];

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        // Read in the test project, the one test-layout.txt names; there the product files and the map are required.
        if (TestLayoutAnalyzer.TestProject(repo, TestLayoutAnalyzer.RuleFileName) is not { } layoutRules) return;
        var layout = TestModuleRule.From(layoutRules);
        if (!context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.AmlProductFiles", out var listed)
            || string.IsNullOrWhiteSpace(listed))
            throw new RuleDataException(Location.None, "build_property.AmlProductFiles is required (Directory.Build.props)");
        if (repo.Files(MapFile, "").FirstOrDefault() is not { File: { } file } || file.GetText(context.CancellationToken) is not { } text)
            throw new RuleDataException(Location.None, $"{MapFile} is required as an additional file");
        var map = new RuleFile(file.Path, text);
        map.AllFields(2);
        var files = Files(listed).ToList();
        var prefixes = map.Rows.Select(r => r.Fields[0]).ToList();
        foreach (var folder in Folders(files).Where(d => !layout.Contexts.Contains(d.Split('/')[2]) && !prefixes.Any(p => Matches(p, d))))
            context.At(Rule, map.Start, $"{folder} is no Context and maps to no module: add its line to {MapFile}");
        foreach (var row in map.Rows.Where(r => r.Fields[0].StartsWith("src/", StringComparison.Ordinal) && !files.Any(f => Matches(r.Fields[0], f))))
            context.At(Rule, map.At(row), $"{row.Fields[0]} matches no product file: update its line");
        if (Repository.IsTestSubset(context.Options)) return;
        var tested = TestClasses.AllTypes(context.Compilation.Assembly.GlobalNamespace).Where(TestClasses.IsTestClass)
            .Select(t => layout.KindAndModule(t.ContainingNamespace.ToDisplayString())?.Module).ToImmutableHashSet();
        foreach (var row in map.Rows)
            foreach (var module in row.Fields[1].Split(',').Where(m => m != All && !tested.Contains(m)))
                context.At(Rule, map.At(row), $"{module} has no tests");
    }

    /// <summary>A map line's prefix matches a path: each "*" segment any one segment, the last part a prefix of its segment.</summary>
    public static bool Matches(string prefix, string path)
    {
        var (p, f) = (prefix.Split('/'), path.Split('/'));
        var last = p.Length - 1;
        return f.Length >= p.Length && Enumerable.Range(0, last).All(i => p[i] == "*" || p[i] == f[i])
            && f[last].StartsWith(p[last], StringComparison.Ordinal);
    }

    /// <summary>The product files below src/, given relative to it as "Aml.Core\IdentityAdjudication\Data\x.json|…", outside bin and obj.</summary>
    public static IEnumerable<string> Files(string listed) =>
        listed.Split('|').Select(f => f.Trim().Replace('\\', '/')).Where(f => f.Length > 0)
            .Where(f => f.Split('/') is { Length: >= 2 } parts && parts[1] is not ("bin" or "obj")).Select(f => "src/" + f);

    /// <summary>The distinct src/&lt;project&gt;/&lt;folder&gt;/ holding the files.</summary>
    public static IOrderedEnumerable<string> Folders(IEnumerable<string> files) =>
        files.Select(f => f.Split(Slash, StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length >= 4)
            .Select(parts => $"src/{parts[1]}/{parts[2]}/").Distinct().OrderBy(d => d, StringComparer.Ordinal);
}
