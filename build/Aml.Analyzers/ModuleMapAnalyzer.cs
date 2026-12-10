using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0018: harness/test-modules.txt, the one map of changed paths to test modules (harness/test.ps1 -Changed): every
/// product folder (src/&lt;project&gt;/&lt;folder&gt;/) falls under a prefix ending in / that maps it, and every module it names but
/// shared has a test class in an Aml.Tests.&lt;Layer&gt;.&lt;Module&gt; namespace, and every line's prefix matches a product file. Read
/// in the test project, which is given the product files by Directory.Build.props (AmlProductFiles).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModuleMapAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0018";
    public const string MapFile = "harness/test-modules.txt";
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
        if (TestLayoutAnalyzer.TestProject(repo, TestLayoutAnalyzer.RuleFileName) is null) return;
        if (!context.Options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.AmlProductFiles", out var listed)
            || string.IsNullOrWhiteSpace(listed))
            throw new RuleDataException(Location.None, "build_property.AmlProductFiles is required (Directory.Build.props)");
        if (repo.Files(MapFile, "").FirstOrDefault() is not { File: { } file } || file.GetText(context.CancellationToken) is not { } text)
            throw new RuleDataException(Location.None, $"{MapFile} is required as an additional file");
        var map = new RuleFile(file.Path, text);
        map.AllFields(2);
        var files = Files(listed).ToList();
        var prefixes = map.Rows.Select(r => r.Fields[0]).Where(p => p.EndsWith("/", StringComparison.Ordinal)).ToList();
        foreach (var folder in Folders(files).Where(d => !prefixes.Any(p => d.StartsWith(p, StringComparison.Ordinal))))
            context.At(Rule, map.Start, $"{folder} maps to no module: add its line to {MapFile}");
        foreach (var row in map.Rows.Where(r => r.Fields[0].StartsWith("src/", StringComparison.Ordinal) && !files.Any(f => f.StartsWith(r.Fields[0], StringComparison.Ordinal))))
            context.At(Rule, map.At(row), $"{row.Fields[0]} matches no product file: update its line");
        var tested = TestClasses.AllTypes(context.Compilation.Assembly.GlobalNamespace).Where(TestClasses.IsTestClass)
            .Select(t => t.ContainingNamespace.ToDisplayString().Split('.') is { Length: 4 } parts ? parts[3] : null)
            .ToImmutableHashSet();
        foreach (var row in map.Rows)
            foreach (var module in row.Fields[1].Split(',').Where(m => m != "shared" && !tested.Contains(m)))
                context.At(Rule, map.At(row), $"{module} has no tests");
    }

    /// <summary>The product files below src/, given relative to it as "Aml.Core\Identity\Data\x.json|…", outside bin and obj.</summary>
    public static IEnumerable<string> Files(string listed) =>
        listed.Split('|').Select(f => f.Trim().Replace('\\', '/')).Where(f => f.Length > 0)
            .Where(f => f.Split('/') is { Length: >= 2 } parts && parts[1] is not ("bin" or "obj")).Select(f => "src/" + f);

    /// <summary>The distinct src/&lt;project&gt;/&lt;folder&gt;/ holding the files.</summary>
    public static IOrderedEnumerable<string> Folders(IEnumerable<string> files) =>
        files.Select(f => f.Split(Slash, StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length >= 4)
            .Select(parts => $"src/{parts[1]}/{parts[2]}/").Distinct().OrderBy(d => d, StringComparer.Ordinal);
}
