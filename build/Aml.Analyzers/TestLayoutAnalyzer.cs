using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0016: every test class lives in <c>Aml.Tests.&lt;Kind&gt;.&lt;Module&gt;</c> of Rules/test-layout.txt and carries exactly one
/// tag attribute of that kind whose objects are product types of that module (<see cref="TestModuleRule"/>), so one kind,
/// module or object runs alone (harness/test.ps1); any other type of the test project lives there or in a support namespace.
/// A folder's types and members are named only in its namespace; a subset build skips "every kind and module has tests".
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TestLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0016";
    public const string RuleFileName = "test-layout.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Test class kind, module and object");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
        context.RegisterCompilationStartAction(start =>
        {
            if (FolderTypes(start.Options, start.Compilation, start.CancellationToken) is { } folders)
                start.RegisterSemanticModelAction(model => OtherFolderUses(model, folders));
        });
    }

    private static (TestModuleRule Layout, HashSet<string> Names)? FolderTypes(AnalyzerOptions options, Compilation compilation, CancellationToken ct)
    {
        if (Repository.Of(options, compilation, ct) is not { } repo) return null;
        try
        {
            if (TestProject(repo, RuleFileName) is not { } rules) return null;
            var layout = TestModuleRule.From(rules);
            var names = TestClasses.AllTypes(compilation.Assembly.GlobalNamespace)
                .Where(t => layout.KindAndModule(t.ContainingNamespace.ToDisplayString()) is not null).SelectMany(t => t.MemberNames.Prepend(t.Name))
                .Concat(layout.Modules);
            return (layout, new HashSet<string>(names, StringComparer.Ordinal));
        }
        catch (RuleDataException) { return null; }
    }

    // A subset build compiles Support, Synthetic and its folders; generated code (a project <Using>) is read, a cref is not.
    private static void OtherFolderUses(SemanticModelAnalysisContext context, (TestModuleRule Layout, HashSet<string> Names) folders)
    {
        var (model, ct) = (context.SemanticModel, context.CancellationToken);
        var root = model.SyntaxTree.GetRoot(ct);
        var fileNamespace = root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>().Where(n => folders.Names.Contains(n.Identifier.ValueText)))
        {
            if (Used(model.GetSymbolInfo(name, ct).Symbol, name) is not (var used, var owner) || folders.Layout.KindAndModule(owner) is null) continue;
            var declaration = name.FirstAncestorOrSelf<BaseNamespaceDeclarationSyntax>() ?? fileNamespace;
            var from = declaration is null ? "the global namespace" : model.GetDeclaredSymbol(declaration, ct)?.ToDisplayString();
            if (from != owner)
                context.ReportDiagnostic(Diagnostic.Create(Rule, name.GetLocation(), $"{used} is used in {from}: a test folder uses only Support, Synthetic and its own types"));
        }
    }

    /// <summary>The type or member a name uses with its namespace, or the namespace a using directive names: a namespace inside a
    /// qualified name is reported by the type at its end.</summary>
    private static (string Used, string Owner)? Used(ISymbol? symbol, SimpleNameSyntax name) => symbol switch
    {
        INamespaceSymbol ns when name.Parent is UsingDirectiveSyntax || name.Parent is QualifiedNameSyntax { Parent: UsingDirectiveSyntax } q && q.Right == name
            => (ns.ToDisplayString(), ns.ToDisplayString()),
        INamedTypeSymbol type => (type.OriginalDefinition.ToDisplayString(), type.ContainingNamespace.ToDisplayString()),
        IMethodSymbol { MethodKind: MethodKind.Constructor } constructor => (constructor.ContainingType.OriginalDefinition.ToDisplayString(), constructor.ContainingType.ContainingNamespace.ToDisplayString()),
        IMethodSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol when symbol.ContainingType is { } type
            => ($"{type.OriginalDefinition.ToDisplayString()}.{symbol.Name}", type.ContainingNamespace.ToDisplayString()),
        _ => null,
    };

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (TestProject(repo, RuleFileName) is not { } rules) return;
        var layout = TestModuleRule.From(rules);
        var support = rules.One("support");
        var supportNames = support.Value.Split(' ');
        var (testedKinds, testedModules) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var type in TestClasses.AllTypes(context.Compilation.Assembly.GlobalNamespace))
        {
            var ns = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
            var isTest = TestClasses.IsTestClass(type);
            var place = layout.KindAndModule(ns);
            var location = type.Locations.FirstOrDefault() ?? rules.Start;
            if (!isTest && ns?.StartsWith("Aml.Tests", StringComparison.Ordinal) != true) continue;
            if (place is null && (isTest || !supportNames.Contains(ns)))
                context.At(Rule, location, $"{type.ToDisplayString()} is in no Aml.Tests.<Kind>.<Module> of {RuleFileName}");
            if (!isTest || place is not { } at) continue;
            testedKinds.Add(at.Kind);
            testedModules.Add(at.Module);
            if (layout.TagProblem(type, at.Kind, at.Module) is { } problem) context.At(Rule, location, $"{type.ToDisplayString()}: {problem}");
        }
        var counted = !Repository.IsTestSubset(context.Options);
        foreach (var (row, name) in layout.Kinds.Where(k => counted && !testedKinds.Contains(k.Kind)).Select(k => (k.Row, k.Kind))
                     .Concat(layout.Modules.Where(m => counted && !testedModules.Contains(m)).Select(m => (layout.ContextsRow, m))))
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
}

/// <summary>
/// The kinds and modules of test-layout.txt. A product namespace's module: Aml.&lt;Project&gt;.&lt;Context&gt;… is that Context,
/// Aml.&lt;Project&gt;.&lt;a "host" segment&gt;… is Host, the "build" namespace and those under it are Build.
/// </summary>
public sealed class TestModuleRule
{
    public const string HostModule = "Host";
    public const string BuildModule = "Build";
    private TestModuleRule(List<(RuleRow Row, string Kind, string Tag)> kinds, RuleRow contextsRow, string[] contexts, string[] host, string build)
    {
        Kinds = kinds;
        ContextsRow = contextsRow;
        Contexts = contexts;
        (Host, Build) = (host, build);
        Modules = [.. contexts, HostModule, BuildModule];
    }

    public IReadOnlyList<string> Host { get; }

    public string Build { get; }

    public IReadOnlyList<(RuleRow Row, string Kind, string Tag)> Kinds { get; }

    public RuleRow ContextsRow { get; }

    public IReadOnlyList<string> Contexts { get; }

    public IReadOnlyList<string> Modules { get; }

    public static TestModuleRule From(RuleFile rules)
    {
        rules.OnlyKeys("project", "kind", "contexts", "host", "build", "support");
        var kinds = rules.Keyed("kind").Select(k => rules.Fields(k.Row, 3) is var f ? (k.Row, f[1], f[2]) : default).ToList();
        if (kinds.Count == 0) throw rules.Error(rules.Start, "no \"kind\" row");
        var contexts = rules.One("contexts");
        return new TestModuleRule(kinds, contexts.Row, contexts.Value.Split(' '), rules.One("host").Value.Split(' '), rules.One("build").Value);
    }

    public string? Of(string? ns)
    {
        if (ns is null) return null;
        if (ns == Build || ns.StartsWith(Build + ".", StringComparison.Ordinal)) return BuildModule;
        var parts = ns.Split('.');
        if (parts.Length < 3 || parts[0] != "Aml") return null;
        return Contexts.Contains(parts[2]) ? parts[2] : Host.Contains(parts[2]) ? HostModule : null;
    }

    public (string Kind, string Module)? KindAndModule(string? ns) =>
        ns?.Split('.') is { Length: 4 } parts && parts[0] == "Aml" && parts[1] == "Tests"
            && Kinds.Any(k => k.Kind == parts[2]) && Modules.Contains(parts[3])
            ? (parts[2], parts[3])
            : null;

    /// <summary>What is wrong with a test class's tag attributes in its kind and module, or null.</summary>
    public string? TagProblem(INamedTypeSymbol type, string kind, string module)
    {
        var tags = type.GetAttributes().Where(a => Kinds.Any(k => k.Tag == a.AttributeClass?.ToDisplayString())).ToList();
        if (tags.Count != 1) return $"carries {tags.Count} tag attributes, not one of {string.Join(", ", Kinds.Select(k => k.Tag))}";
        var tagKind = Kinds.First(k => k.Tag == tags[0].AttributeClass!.ToDisplayString()).Kind;
        if (tagKind != kind) return $"its tag is of kind {tagKind}, its namespace of {kind}";
        var objects = Objects(tags[0]).ToList();
        if (objects.Count == 0) return "its tag names no object";
        var other = objects.FirstOrDefault(o => Of(Namespace(o)) != module);
        return other is null ? null : $"its object {other.ToDisplayString()} is of module {Of(Namespace(other)) ?? "none"}, its namespace of {module}";
    }

    private static string? Namespace(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;

    private static IEnumerable<ITypeSymbol> Objects(AttributeData tag) =>
        tag.ConstructorArguments.SelectMany(a => a.Kind == TypedConstantKind.Array ? a.Values : ImmutableArray.Create(a))
            .Select(v => v.Value).OfType<ITypeSymbol>();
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
