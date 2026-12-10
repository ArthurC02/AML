using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0019: the rules read the repository through the properties Directory.Build.props gives every project; without them each
/// rule would pass unseen, so their absence fails the project.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class WiringAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0019";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Analyzer wiring");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(c =>
        {
            if (Repository.Of(c) is null)
                c.At(Rule, Location.None, "build_property.AmlRepositoryRoot and build_property.ProjectDir are required, the project under the root (Directory.Build.props): without them no AML rule runs");
        });
    }
}
