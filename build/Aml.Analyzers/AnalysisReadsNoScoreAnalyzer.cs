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

public sealed class AnalysisMethod
{
    private readonly IReadOnlyList<IMethodSymbol> _overloads;

    public AnalysisMethod(Compilation compilation, RuleFile rules)
    {
        var keyed = rules.One("analysis");
        var (typeName, method) = rules.Split(keyed, " ");
        var type = compilation.Assembly.GetTypeByMetadataName(typeName) ?? throw rules.Error(rules.At(keyed.Row), $"{typeName} is no type of Aml.Core");
        _overloads = [.. type.GetMembers(method).OfType<IMethodSymbol>()
            .Where(m => m.IsStatic && m.DeclaredAccessibility == Accessibility.Public && m.MethodKind == MethodKind.Ordinary)];
        if (_overloads.Count == 0) throw rules.Error(rules.At(keyed.Row), $"{typeName} has no public static {method}");
        Name = $"{type.Name}.{method}";
        At = type.Locations[0];
    }

    public string Name { get; }
    public Location At { get; }

    public IEnumerable<ITypeSymbol> Taken => _overloads.SelectMany(m => m.Parameters).SelectMany(p => Within(p.Type));

    public IEnumerable<ITypeSymbol> Returned
    {
        get
        {
            var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            var queue = new Queue<ITypeSymbol>(_overloads.Select(m => m.ReturnType));
            while (queue.Count > 0)
                Within(queue.Dequeue()).Where(t => InCore(t) && seen.Add(t)).SelectMany(PublicProperties).ToList().ForEach(p => queue.Enqueue(p.Type));
            return seen;
        }
    }

    private static IEnumerable<ITypeSymbol> Within(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { IsGenericType: true } named => named.TypeArguments.SelectMany(Within).Prepend(type),
        IArrayTypeSymbol array => Within(array.ElementType).Prepend(type),
        IPointerTypeSymbol pointer => Within(pointer.PointedAtType).Prepend(type),
        _ => [type],
    };

    private static bool InCore(ITypeSymbol type) =>
        (type is IArrayTypeSymbol array ? array.ElementType : type).ContainingNamespace?.ToDisplayString().StartsWith("Aml.Core", StringComparison.Ordinal) == true;

    private static IEnumerable<IPropertySymbol> PublicProperties(ITypeSymbol type) =>
        TestClasses.Chain(type, t => t.BaseType).SelectMany(t => t.GetMembers()).OfType<IPropertySymbol>().Where(p => p.DeclaredAccessibility == Accessibility.Public);
}
