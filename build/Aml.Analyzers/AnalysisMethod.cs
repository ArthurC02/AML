using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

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
