using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AnalysisReadsNoScoreAnalyzer() : RepositoryAnalyzer("AML0012", "Analysis reads no score")
{
    private const string RuleFileName = "analysis-reads-no-score.txt";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("name", "allow", "analysis", "result", "score");
        var score = new Regex($@"\b(?:{string.Join("|", rules.Values("name"))})\b");
        var allowed = rules.Values("allow").ToList();
        var naming = repo.Matches(repo.Sources().Where(s => !allowed.Contains(s.Path)), score);
        var unused = rules.Keyed("allow").Where(a => repo.Missing(a.Value) || (repo.InProject(a.Value) && !repo.Matches(repo.Sources(a.Value), score).Any()))
            .Select(a => (rules.At(a.Row), $"{a.Value} is listed but does not name the score: remove its row"));
        return naming.Concat(unused).Concat(repo.IsCore ? InCore(repo, rules) : []);
    }

    private static IEnumerable<Finding> InCore(Repository repo, RuleFile rules)
    {
        var declared = new HashSet<string>(TestClasses.AllTypes(repo.Compilation.Assembly.GlobalNamespace)
            .SelectMany(t => t.MemberNames.Prepend(t.Name).Concat(t.ContainingNamespace.ToDisplayString().Split('.'))), StringComparer.Ordinal);
        var gone = rules.Keyed("name").Where(n => !declared.Contains(n.Value)).Select(n => (rules.At(n.Row), $"{RuleFileName}: Aml.Core declares no {n.Value}: update its row"));
        var analysis = new AnalysisMethod(repo.Compilation, rules);
        var (resultRow, result) = rules.One("result");
        var (scoreRow, scoreNamespace) = rules.One("score");
        if (repo.Compilation.Assembly.GetTypeByMetadataName(result) is null) throw rules.Error(rules.At(resultRow), $"{result} is no type of Aml.Core");
        if (!repo.HasNamespace(scoreNamespace)) throw rules.Error(rules.At(scoreRow), $"{scoreNamespace} is no namespace of Aml.Core");
        var returned = analysis.Returned.ToList();
        var scores = analysis.Taken.Concat(returned).Where(t => t.ContainingNamespace?.ToDisplayString() == scoreNamespace).Select(FullName).Distinct()
            .Select(name => (analysis.At, $"{analysis.Name} takes or returns {name}, of the score"));
        return gone.Concat(returned.Any(t => FullName(t) == result) ? [] : [(analysis.At, $"{analysis.Name} no longer returns {result}: update {RuleFileName}")])
            .Concat(scores);
    }

    private static string FullName(ITypeSymbol type) => $"{type.ContainingNamespace?.ToDisplayString()}.{type.Name}";
}
