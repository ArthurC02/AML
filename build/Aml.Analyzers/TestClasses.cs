using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

public static class TestClasses
{
    public static bool IsTestClass(INamedTypeSymbol type) => FactMethods(type).Any();

    public static IEnumerable<IMethodSymbol> FactMethods(INamedTypeSymbol type)
    {
        var methods = Symbols.Members(type).OfType<IMethodSymbol>()
            .Where(m => m.DeclaredAccessibility == Accessibility.Public && m.MethodKind == MethodKind.Ordinary).ToList();
        var overridden = new HashSet<ISymbol?>(methods.Select(m => m.OverriddenMethod?.OriginalDefinition), SymbolEqualityComparer.Default);
        return methods.Where(m => !overridden.Contains(m.OriginalDefinition) && (!m.IsStatic || m.ContainingType.Equals(type, SymbolEqualityComparer.Default)) && IsFact(m));
    }

    private static bool IsFact(IMethodSymbol method) =>
        Symbols.Chain(method, m => m.OverriddenMethod).SelectMany(m => m.GetAttributes())
            .Any(a => Symbols.Chain(a.AttributeClass, t => t.BaseType).Any(t => t.ToDisplayString() == "Xunit.FactAttribute"));
}
