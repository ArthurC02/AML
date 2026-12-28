using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

public static class TestClasses
{
    public static IEnumerable<INamedTypeSymbol> TopLevelTypes(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(TopLevelTypes));

    public static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns) => TopLevelTypes(ns).SelectMany(Nested);

    private static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) => type.GetTypeMembers().SelectMany(Nested).Prepend(type);

    public static bool IsTestClass(INamedTypeSymbol type) => FactMethods(type).Any();

    public static IEnumerable<IMethodSymbol> FactMethods(INamedTypeSymbol type)
    {
        var methods = Chain(type, t => t.BaseType).SelectMany(t => t.GetMembers()).OfType<IMethodSymbol>()
            .Where(m => m.DeclaredAccessibility == Accessibility.Public && m.MethodKind == MethodKind.Ordinary).ToList();
        var overridden = new HashSet<ISymbol?>(methods.Select(m => m.OverriddenMethod?.OriginalDefinition), SymbolEqualityComparer.Default);
        return methods.Where(m => !overridden.Contains(m.OriginalDefinition) && (!m.IsStatic || m.ContainingType.Equals(type, SymbolEqualityComparer.Default)) && IsFact(m));
    }

    private static bool IsFact(IMethodSymbol method) =>
        Chain(method, m => m.OverriddenMethod).SelectMany(m => m.GetAttributes())
            .Any(a => Chain(a.AttributeClass, t => t.BaseType).Any(t => t.ToDisplayString() == "Xunit.FactAttribute"));

    public static IEnumerable<T> Chain<T>(T? first, Func<T, T?> next) where T : class
    {
        for (var item = first; item is not null; item = next(item)) yield return item;
    }
}
