using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestPyramidAnalyzer() : RepositoryAnalyzer("AML0017", "Test pyramid")
{
    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (TestLayoutAnalyzer.TestProject(repo, "test-pyramid.txt") is not { } rules) return [];
        var ratios = rules.Rows.Where(r => r.Fields[0] != "project").ToList();
        if (ratios.Count == 0) throw rules.Error(rules.Start, "no \"<layer> >= <n> x <layer>\" row");
        rules.Refuse(r => r.Fields[0] != "project" && (r.Fields.Length != 5 || r.Fields[1] != ">=" || r.Fields[3] != "x"), "expected \"<layer> >= <n> x <layer above>\"");
        if (repo.IsTestSubset) return [];
        var tests = TestClasses.AllTypes(repo.Compilation.Assembly.GlobalNamespace).SelectMany(t => TestClasses.FactMethods(t).Select(_ => Layer(t))).ToLookup(l => l);
        return from row in ratios
               let below = tests[row.Fields[0]].Count()
               let above = tests[row.Fields[4]].Count()
               let ratio = rules.Number(row, row.Fields[2])
               where below == 0 || above == 0 || below < ratio * above
               select (rules.At(row), $"{row.Fields[0]} {below} vs {row.Fields[4]} {above}: {row.Text}");
    }

    private static string Layer(INamedTypeSymbol type) =>
        type.ContainingNamespace.ToDisplayString().Split('.') is { Length: >= 3 } parts ? parts[2] : "none";
}
