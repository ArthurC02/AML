using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0017: each kind of the pyramid has fewer tests than the one under it, by the ratios of Rules/test-pyramid.txt: E2E
/// drives a host, Integration runs components together or a real resource, Unit one rule or type in memory; Architecture
/// and Performance stand outside it. A test is a [Fact] or [Theory] method, counted once whatever its rows, by its class's
/// namespace segment Aml.Tests.&lt;Kind&gt;; every kind named has a test. A subset build of the test project skips the counts.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestPyramidAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0017";
    public const string RuleFileName = "test-pyramid.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Test pyramid");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (TestLayoutAnalyzer.TestProject(repo, RuleFileName) is not { } rules) return;
        var ratios = rules.Rows.Where(r => r.Fields[0] != "project").ToList();
        if (ratios.Count == 0) throw rules.Error(rules.Start, "no \"<layer> >= <n> x <layer>\" row");
        if (ratios.FirstOrDefault(r => r.Fields.Length != 5 || r.Fields[1] != ">=" || r.Fields[3] != "x") is { } odd)
            throw rules.Error(rules.At(odd), $"expected \"<layer> >= <n> x <layer above>\": {odd.Text}");
        if (Repository.IsTestSubset(context.Options)) return;
        var counts = TestClasses.AllTypes(context.Compilation.Assembly.GlobalNamespace)
            .SelectMany(t => TestClasses.FactMethods(t).Select(_ => Layer(t)))
            .GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var row in ratios)
        {
            var (lower, ratio, upper) = (row.Fields[0], rules.Number(row, row.Fields[2]), row.Fields[4]);
            var (below, above) = (Count(counts, lower), Count(counts, upper));
            if (below == 0 || above == 0 || below < ratio * above)
                context.At(Rule, rules.At(row), $"{lower} {below} vs {upper} {above}: {row.Text}");
        }
    }

    private static int Count(System.Collections.Generic.Dictionary<string, int> counts, string layer) => counts.TryGetValue(layer, out var n) ? n : 0;

    private static string Layer(INamedTypeSymbol type) =>
        type.ContainingNamespace.ToDisplayString().Split('.') is { Length: >= 3 } parts ? parts[2] : "none";
}
