using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class InfraNamesOnlyPortsAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0007";
    private const string Infra = "src/Aml.Infra/";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Infra names only the storage ports");
    private static readonly Regex Name = new(@"(?<![\w.@])(?:(?:global\s*::\s*)?@?Aml\s*\.\s*)?@?Services\b(?!\s*\.\s*@?Ports\b)(?=\s*[.;])");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (repo.Project != Infra) return;
        foreach (var (path, tree) in repo.Sources(Infra))
            foreach (Match m in Name.Matches(CSharpText.MaskKeepingHoles(tree.GetText(context.CancellationToken).ToString())))
                context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value}");
    }
}
