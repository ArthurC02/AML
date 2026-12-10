using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0006: no Aml.Core file names Aml.Services or Aml.Infra. Read over the text with comments and literals masked,
/// interpolation holes read as code; a type reached through an alias, a var or a generic argument is not seen.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreNamesNoOuterLayerAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0006";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Core names no outer layer");
    private static readonly Regex Name = new(@"(?<![\w.])(?:global\s*::\s*)?@?Aml\s*\.\s*@?(?:Services|Infra)\b");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsCore) return;
        foreach (var (path, tree) in repo.Sources(CoreLayoutAnalyzer.Core))
            foreach (Match m in Name.Matches(CSharpText.MaskKeepingHoles(tree.GetText(context.CancellationToken).ToString())))
                context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value}");
    }
}
