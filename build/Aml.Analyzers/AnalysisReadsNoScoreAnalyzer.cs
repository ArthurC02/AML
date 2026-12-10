using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0012: the score explains and never decides (docs/decisions.md#identity-and-identification, user 2026-12-07): only the
/// files of Rules/analysis-reads-no-score.txt, which build, carry, store or print the account, name anything of the score,
/// every other file under src/ names none, every listed file names it, and the analysis neither takes nor returns a score
/// (its parameters, and its result's records through their public properties, down to the Core types they hold). The names
/// are read over the text with comments and literals masked; a score passed on under another name is not seen.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AnalysisReadsNoScoreAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0012";
    public const string RuleFileName = "analysis-reads-no-score.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Analysis reads no score");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsProduct) return;
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("name", "allow", "analysis", "result", "score");
        var score = new Regex($@"\b(?:{string.Join("|", rules.Values("name"))})\b");
        var allowed = rules.Keyed("allow").ToList();
        var naming = new HashSet<string>(StringComparer.Ordinal);
        var compiled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, tree) in repo.Sources(repo.Project))
        {
            compiled.Add(path);
            var matches = score.Matches(CSharpText.Mask(tree.GetText(context.CancellationToken).ToString())).Cast<Match>().ToList();
            if (matches.Count > 0) naming.Add(path);
            if (allowed.Any(a => a.Value == path)) continue;
            foreach (var m in matches) context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value}");
        }
        foreach (var (row, path) in allowed.Where(a => repo.InProject(a.Value) ? !naming.Contains(a.Value) : repo.Missing(a.Value, compiled)))
            context.At(Rule, rules.At(row), $"{path} is listed but does not name the score: remove its row");
        if (!repo.IsCore) return;
        foreach (var (row, name) in rules.Keyed("name").Where(n => !repo.Declares(n.Value)))
            context.At(Rule, rules.At(row), $"{RuleFileName}: Aml.Core declares no {name}: update its row");
        var (analyzer, method, analysisRow) = Members.Analysis(context.Compilation, rules);
        var (resultRow, result) = rules.One("result");
        var (scoreRow, scoreNamespace) = rules.One("score");
        if (context.Compilation.Assembly.GetTypeByMetadataName(result) is null) throw rules.Error(rules.At(resultRow), $"{result} is no type of Aml.Core");
        if (!repo.HasNamespace(scoreNamespace)) throw rules.Error(rules.At(scoreRow), $"{scoreNamespace} is no namespace of Aml.Core");
        foreach (var message in Analysis(analyzer, method, result, scoreNamespace))
            context.At(Rule, analyzer.Locations.FirstOrDefault() ?? rules.At(analysisRow), message);
    }

    public static IEnumerable<string> Analysis(INamedTypeSymbol analyzer, string method, string result, string scoreNamespace)
    {
        var analyze = Members.PublicStaticMethods(analyzer, method).ToList();
        if (analyze.Count == 0) { yield return $"{analyzer.Name} has no public static {method}"; yield break; }
        var taken = analyze.SelectMany(m => m.Parameters).SelectMany(p => Members.Within(p.Type));
        var seen = Members.Reached(analyze.Select(m => m.ReturnType));
        if (!seen.Any(t => FullName(t) == result)) yield return $"{analyzer.Name}.{method} no longer returns {result}: update {RuleFileName}";
        foreach (var name in taken.Concat(seen).Where(t => t.ContainingNamespace?.ToDisplayString() == scoreNamespace).Select(FullName).Distinct())
            yield return $"{analyzer.Name}.{method} takes or returns {name}, of the score";
    }

    private static string FullName(ITypeSymbol type) => $"{type.ContainingNamespace?.ToDisplayString()}.{type.Name}";
}

/// <summary>The type walks the analysis rules share, written as reflection's GetMethods and GetProperties read them.</summary>
public static class Members
{
    /// <summary>The analysis row's type and method, both required to exist in the compilation that declares the analysis.</summary>
    public static (INamedTypeSymbol Type, string Method, RuleRow Row) Analysis(Compilation compilation, RuleFile rules)
    {
        var (row, value) = rules.One("analysis");
        var (typeName, method) = rules.Split(row, value, " ");
        var type = compilation.Assembly.GetTypeByMetadataName(typeName) ?? throw rules.Error(rules.At(row), $"{typeName} is no type of Aml.Core");
        return PublicStaticMethods(type, method).Any() ? (type, method, row) : throw rules.Error(rules.At(row), $"{typeName} has no public static {method}");
    }

    public static IEnumerable<IMethodSymbol> PublicStaticMethods(INamedTypeSymbol type, string name) =>
        type.GetMembers(name).OfType<IMethodSymbol>().Where(m => m.IsStatic && m.DeclaredAccessibility == Accessibility.Public && m.MethodKind == MethodKind.Ordinary);

    /// <summary>The type, and its type arguments and element types, recursively.</summary>
    public static IEnumerable<ITypeSymbol> Within(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol { IsGenericType: true } named => named.TypeArguments.SelectMany(Within).Prepend(type),
        IArrayTypeSymbol array => Within(array.ElementType).Prepend(type),
        IPointerTypeSymbol pointer => Within(pointer.PointedAtType).Prepend(type),
        _ => [type],
    };

    /// <summary>The Aml.Core types reached from the roots through public properties, each with the types within it.</summary>
    public static HashSet<ITypeSymbol> Reached(IEnumerable<ITypeSymbol> roots)
    {
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var queue = new Queue<ITypeSymbol>(roots);
        while (queue.Count > 0)
            foreach (var x in Within(queue.Dequeue()).Where(x => InCore(x) && seen.Add(x)))
                foreach (var p in PublicProperties(x)) queue.Enqueue(p.Type);
        return seen;
    }

    private static bool InCore(ITypeSymbol type) =>
        (type is IArrayTypeSymbol array ? array.ElementType : type).ContainingNamespace?.ToDisplayString().StartsWith("Aml.Core", StringComparison.Ordinal) == true;

    private static IEnumerable<IPropertySymbol> PublicProperties(ITypeSymbol type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            foreach (var p in t.GetMembers().OfType<IPropertySymbol>().Where(p => p.DeclaredAccessibility == Accessibility.Public))
                yield return p;
    }
}
