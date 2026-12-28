using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Aml.Analyzers;

public sealed class NameUseRule(IEnumerable<string> names, Func<NameUse, string?> problem)
{
    private readonly HashSet<string> _names = new(names.SelectMany(n => new[] { n, n.Replace("Attribute", "") }), StringComparer.Ordinal);

    public IEnumerable<Finding> Findings(SemanticModel model, CancellationToken cancellationToken) =>
        from name in model.SyntaxTree.GetRoot(cancellationToken).DescendantNodes().OfType<SimpleNameSyntax>()
        where _names.Contains(name.Identifier.ValueText)
        let use = NameUse.Of(name, model)
        where use is not null
        let message = problem(use)
        where message is not null
        select (name.GetLocation(), message);
}

public sealed class NameUse
{
    private readonly SimpleNameSyntax _name;
    private readonly SemanticModel _model;

    private NameUse(SimpleNameSyntax name, SemanticModel model, (string Used, string Owner) symbol)
    {
        _name = name;
        _model = model;
        (Used, Owner) = symbol;
    }

    public string Used { get; }
    public string Owner { get; }

    public string? From =>
        (_name.FirstAncestorOrSelf<BaseNamespaceDeclarationSyntax>() ?? _model.SyntaxTree.GetRoot().DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault())
            is { } declaration ? _model.GetDeclaredSymbol(declaration)?.ToDisplayString() : null;

    public bool IsGlobalUsing => _name.FirstAncestorOrSelf<UsingDirectiveSyntax>()?.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) == true;

    public static NameUse? Of(SimpleNameSyntax name, SemanticModel model) =>
        Symbol(model.GetSymbolInfo(name).Symbol, name) is { } symbol ? new NameUse(name, model, symbol) : null;

    private static (string Used, string Owner)? Symbol(ISymbol? symbol, SimpleNameSyntax name) => symbol switch
    {
        INamespaceSymbol ns when name.Parent is UsingDirectiveSyntax || name.Parent is QualifiedNameSyntax { Parent: UsingDirectiveSyntax } q && q.Right == name
            => (ns.ToDisplayString(), ns.ToDisplayString()),
        INamedTypeSymbol type => (type.OriginalDefinition.ToDisplayString(), type.ContainingNamespace.ToDisplayString()),
        IMethodSymbol { MethodKind: MethodKind.Constructor } constructor => Symbol(constructor.ContainingType, name),
        IMethodSymbol or IFieldSymbol or IPropertySymbol or IEventSymbol when symbol.ContainingType is { } type
            => ($"{type.OriginalDefinition.ToDisplayString()}.{symbol.Name}", type.ContainingNamespace.ToDisplayString()),
        _ => null,
    };
}
