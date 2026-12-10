using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0016: every test class lives in <c>Aml.Tests.&lt;Layer&gt;.&lt;Module&gt;</c> of Rules/test-layout.txt, so one module's tests
/// run alone (harness/test.ps1); any other type of the test project lives there or in a support namespace.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0016";
    public const string RuleFileName = "test-layout.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Test class layer and module");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (TestProject(repo, RuleFileName) is not { } rules) return;
        rules.OnlyKeys("project", "layers", "modules", "support");
        var layers = rules.One("layers");
        var modules = rules.One("modules");
        var support = rules.One("support");
        var (layerNames, moduleNames, supportNames) = (layers.Value.Split(' '), modules.Value.Split(' '), support.Value.Split(' '));
        var (testedLayers, testedModules) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var type in TestClasses.TopLevelTypes(context.Compilation.Assembly.GlobalNamespace))
        {
            var ns = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
            var isTest = TestClasses.IsTestClass(type);
            if (isTest && ns?.Split('.') is { Length: 4 } parts && parts[0] == "Aml" && parts[1] == "Tests")
            {
                testedLayers.Add(parts[2]);
                testedModules.Add(parts[3]);
            }
            if (!isTest && ns?.StartsWith("Aml.Tests", StringComparison.Ordinal) != true) continue;
            if (IsLayerModule(ns, layerNames, moduleNames) || (!isTest && supportNames.Contains(ns))) continue;
            context.At(Rule, type.Locations.FirstOrDefault() ?? rules.Start, $"{type.ToDisplayString()} is in no Aml.Tests.<Layer>.<Module> of {RuleFileName}");
        }
        foreach (var (row, name) in layerNames.Where(l => !testedLayers.Contains(l)).Select(l => (layers.Row, l))
                     .Concat(moduleNames.Where(m => !testedModules.Contains(m)).Select(m => (modules.Row, m))))
            context.At(Rule, rules.At(row), $"{RuleFileName}: no test class is in {name}: update its row");
        foreach (var name in supportNames.Where(s => !repo.HasNamespace(s)))
            context.At(Rule, rules.At(support.Row), $"{RuleFileName}: {name} is no namespace of the test project: update its row");
    }

    /// <summary>
    /// The rule data of a test project rule where it applies: in the project its "project" row names. Aml.Core, which sees every
    /// project file, answers for a missing file and for a row naming no project; elsewhere the rule is silent but there.
    /// </summary>
    public static RuleFile? TestProject(Repository repo, string ruleFileName)
    {
        if (!repo.IsCore && !repo.Files(Repository.RulesFolder + ruleFileName, "").Any()) return null;
        var rules = repo.Rules(ruleFileName);
        var (row, project) = rules.One("project");
        if (repo.IsCore && !repo.Projects("").Contains(project)) throw rules.Error(rules.At(row), $"{project} is no project of the repository");
        return project == repo.Project ? rules : null;
    }

    private static bool IsLayerModule(string? ns, string[] layers, string[] modules) =>
        ns?.Split('.') is { Length: 4 } parts && parts[0] == "Aml" && parts[1] == "Tests" && layers.Contains(parts[2]) && modules.Contains(parts[3]);
}

/// <summary>Test classes as reflection saw them: a type with a public method, its own or inherited, marked [Fact] or a kind of it.</summary>
public static class TestClasses
{
    public static IEnumerable<INamedTypeSymbol> TopLevelTypes(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(TopLevelTypes));

    public static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns) => TopLevelTypes(ns).SelectMany(Nested);

    private static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) => type.GetTypeMembers().SelectMany(Nested).Prepend(type);

    public static bool IsTestClass(INamedTypeSymbol type) => FactMethods(type).Any();

    public static IEnumerable<IMethodSymbol> FactMethods(INamedTypeSymbol type)
    {
        var overridden = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        for (var t = type; t is not null; t = t.BaseType)
            foreach (var m in t.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public && m.MethodKind == MethodKind.Ordinary))
            {
                if (m.OverriddenMethod is { } o) overridden.Add(o.OriginalDefinition);
                if (!overridden.Contains(m.OriginalDefinition) && (t.Equals(type, SymbolEqualityComparer.Default) || !m.IsStatic) && IsFact(m)) yield return m;
            }
    }

    private static bool IsFact(IMethodSymbol method)
    {
        for (var m = method; m is not null; m = m.OverriddenMethod)
            if (m.GetAttributes().Any(a => IsFactAttribute(a.AttributeClass))) return true;
        return false;
    }

    private static bool IsFactAttribute(INamedTypeSymbol? type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.ToDisplayString() == "Xunit.FactAttribute") return true;
        return false;
    }
}
