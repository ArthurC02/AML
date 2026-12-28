using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

public sealed class TestModuleRule
{
    private const string HostModule = "Host";
    private const string BuildModule = "Build";
    private readonly RuleRow _contextsRow;
    private readonly IReadOnlyList<(RuleRow Row, string Kind, string Tag)> _kinds;

    public TestModuleRule(RuleFile rules)
    {
        rules.OnlyKeys("project", "kind", "contexts", "host", "build", "support");
        _kinds = [.. rules.Keyed("kind").Select(k => (k.Row, rules.Fields(k.Row, 3)[1], rules.Fields(k.Row, 3)[2]))];
        if (_kinds.Count == 0) throw rules.Error(rules.Start, "no \"kind\" row");
        (_contextsRow, var contexts) = rules.One("contexts");
        Contexts = contexts.Split(' ');
        Host = rules.One("host").Value.Split(' ');
        Build = rules.One("build").Value;
        Modules = [.. Contexts, HostModule, BuildModule];
    }

    public IReadOnlyList<string> Contexts { get; }
    public IReadOnlyList<string> Host { get; }
    public string Build { get; }
    public IReadOnlyList<string> Modules { get; }

    public string? Of(string? ns)
    {
        if (ns is null) return null;
        if (ns == Build || ns.StartsWith(Build + ".", StringComparison.Ordinal)) return BuildModule;
        var parts = ns.Split('.');
        if (parts.Length < 3 || parts[0] != "Aml") return null;
        if (Contexts.Contains(parts[2])) return parts[2];
        return Host.Contains(parts[2]) ? HostModule : null;
    }

    public (string Kind, string Module)? KindAndModule(string? ns) =>
        ns?.Split('.') is { Length: 4 } parts && parts[0] == "Aml" && parts[1] == "Tests"
            && _kinds.Any(k => k.Kind == parts[2]) && Modules.Contains(parts[3])
            ? (parts[2], parts[3])
            : null;

    public IEnumerable<(RuleRow Row, string Problem)> Empty(IReadOnlyCollection<(string Kind, string Module)> tested) =>
        _kinds.Where(k => tested.All(t => t.Kind != k.Kind)).Select(k => (k.Row, k.Kind))
            .Concat(Modules.Where(m => tested.All(t => t.Module != m)).Select(m => (_contextsRow, m)))
            .Select(e => (e.Item1, $"no test class is in {e.Item2}"));

    public string? TagProblem(INamedTypeSymbol type, (string Kind, string Module) place)
    {
        var tags = type.GetAttributes().Where(a => _kinds.Any(k => k.Tag == a.AttributeClass?.ToDisplayString())).ToList();
        if (tags.Count != 1) return $"carries {tags.Count} tag attributes, not one of {string.Join(", ", _kinds.Select(k => k.Tag))}";
        var tagKind = _kinds.First(k => k.Tag == tags[0].AttributeClass!.ToDisplayString()).Kind;
        if (tagKind != place.Kind) return $"its tag is of kind {tagKind}, its namespace of {place.Kind}";
        var objects = Objects(tags[0]).ToList();
        if (objects.Count == 0) return "its tag names no object";
        return objects.FirstOrDefault(o => Of(Namespace(o)) != place.Module) is { } other
            ? $"its object {other.ToDisplayString()} is of module {Of(Namespace(other)) ?? "none"}, its namespace of {place.Module}"
            : null;
    }

    public static string? Namespace(ITypeSymbol type) =>
        type.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : null;

    private static IEnumerable<ITypeSymbol> Objects(AttributeData tag) =>
        tag.ConstructorArguments.SelectMany(a => a.Kind == TypedConstantKind.Array ? a.Values : ImmutableArray.Create(a))
            .Select(v => v.Value).OfType<ITypeSymbol>();
}
