using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ParameterCountAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0023";
    private const int Limit = 3;
    private static readonly ImmutableHashSet<string> GivenByAttribute = ImmutableHashSet.Create(
        "Microsoft.Extensions.Logging.LoggerMessageAttribute", "System.Runtime.InteropServices.DllImportAttribute", "System.Runtime.InteropServices.LibraryImportAttribute");
    private static readonly DiagnosticDescriptor Rule = new(Id, "Parameter count", "{0} parameters: {1} is the limit, a CancellationToken not counted",
        "Design", DiagnosticSeverity.Error, isEnabledByDefault: false);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.ParameterList, SyntaxKind.BracketedParameterList);
    }

    private static void Analyze(SyntaxNodeAnalysisContext context)
    {
        var list = (BaseParameterListSyntax)context.Node;
        if (list.Parent is null or RecordDeclarationSyntax || list.Parameters.Count <= Limit) return;
        var counted = list.Parameters.Count(p => context.SemanticModel.GetDeclaredSymbol(p, context.CancellationToken)?.Type is not { } type || !IsToken(type));
        if (counted <= Limit || context.SemanticModel.GetDeclaredSymbol(list.Parent, context.CancellationToken) is { } member && IsGiven(member)) return;
        context.ReportDiagnostic(Diagnostic.Create(Rule, list.GetLocation(), counted, Limit));
    }

    private static bool IsToken(ITypeSymbol type) => type.ToDisplayString() == "System.Threading.CancellationToken";

    private static bool IsGiven(ISymbol member) =>
        member.IsOverride || HasGivenFields(member)
        || member is IMethodSymbol or IPropertySymbol && member.ContainingType.AllInterfaces.SelectMany(i => i.GetMembers())
            .Any(m => member.Equals(member.ContainingType.FindImplementationForInterfaceMember(m), SymbolEqualityComparer.Default));

    private static bool HasGivenFields(ISymbol member) => member is IMethodSymbol method
        && new[] { method, method.PartialDefinitionPart, method.PartialImplementationPart }.OfType<IMethodSymbol>().SelectMany(m => m.GetAttributes())
            .Any(a => a.AttributeClass is { } type && GivenByAttribute.Contains(type.ToDisplayString()));
}
