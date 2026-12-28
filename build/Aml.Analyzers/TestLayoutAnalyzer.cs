using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestLayoutAnalyzer() : RepositoryAnalyzer("AML0016", "Test class kind, module and object")
{
    public const string RuleFileName = "test-layout.txt";

    protected override NameUseRule? Uses(Repository repo)
    {
        if (TestProject(repo, RuleFileName) is not { } rules) return null;
        var layout = new TestModuleRule(rules);
        var names = TestClasses.AllTypes(repo.Compilation.Assembly.GlobalNamespace)
            .Where(t => layout.KindAndModule(t.ContainingNamespace.ToDisplayString()) is not null).SelectMany(t => t.MemberNames.Prepend(t.Name));
        return new NameUseRule(names.Concat(layout.Modules), use => layout.KindAndModule(use.Owner) is null || use.From == use.Owner
            ? null
            : $"{use.Used} is used in {use.From ?? "the global namespace"}: a test folder uses only Support, Synthetic and its own types");
    }

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (TestProject(repo, RuleFileName) is not { } rules) return [];
        var layout = new TestModuleRule(rules);
        var (supportRow, support) = rules.One("support");
        var types = TestClasses.AllTypes(repo.Compilation.Assembly.GlobalNamespace)
            .Select(t => (Type: t, IsTest: TestClasses.IsTestClass(t), Place: layout.KindAndModule(TestModuleRule.Namespace(t)))).ToList();
        var misplaced = types.Where(t => t.Place is null && (t.IsTest || IsUnknown(TestModuleRule.Namespace(t.Type), support)))
            .Select(t => (t.Type, Problem: $" is in no Aml.Tests.<Kind>.<Module> of {RuleFileName}"));
        var tests = types.Where(t => t.IsTest && t.Place is not null).ToList();
        var mistagged = tests.Select(t => (t.Type, Problem: layout.TagProblem(t.Type, t.Place!.Value))).Where(t => t.Problem is not null).Select(t => (t.Type, Problem: ": " + t.Problem));
        var empty = repo.IsTestSubset ? [] : layout.Empty([.. tests.Select(t => t.Place!.Value)]);
        var gone = support.Split(' ').Where(s => !repo.HasNamespace(s)).Select(s => (supportRow, $"{s} is no namespace of the test project"));
        return misplaced.Concat(mistagged).Select(t => (t.Type.Locations[0], t.Type.ToDisplayString() + t.Problem))
            .Concat(empty.Concat(gone).Select(r => (rules.At(r.Item1), $"{RuleFileName}: {r.Item2}: update its row")));
    }

    private static bool IsUnknown(string? ns, string support) => ns?.StartsWith("Aml.Tests", StringComparison.Ordinal) == true && !support.Split(' ').Contains(ns);

    public static RuleFile? TestProject(Repository repo, string ruleFileName)
    {
        if (!repo.IsCore && !repo.HasRules(ruleFileName)) return null;
        var rules = repo.Rules(ruleFileName);
        var (row, project) = rules.One("project");
        if (repo.IsCore && !repo.Projects("").Contains(project)) throw rules.Error(rules.At(row), $"{project} is no project of the repository");
        return project == repo.Project ? rules : null;
    }
}
