using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

public static class Symbols
{
    public static IEnumerable<INamedTypeSymbol> TopLevelTypes(Compilation compilation) => Types(compilation.Assembly.GlobalNamespace);

    public static IEnumerable<INamedTypeSymbol> AllTypes(Compilation compilation) => TopLevelTypes(compilation).SelectMany(Nested);

    public static IEnumerable<ISymbol> Members(ITypeSymbol type) => Chain(type, t => t.BaseType).SelectMany(t => t.GetMembers());

    private static IEnumerable<INamedTypeSymbol> Types(INamespaceSymbol ns) => ns.GetTypeMembers().Concat(ns.GetNamespaceMembers().SelectMany(Types));

    private static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type) => type.GetTypeMembers().SelectMany(Nested).Prepend(type);

    public static IEnumerable<T> Chain<T>(T? first, Func<T, T?> next) where T : class
    {
        for (var item = first; item is not null; item = next(item)) yield return item;
    }
}
