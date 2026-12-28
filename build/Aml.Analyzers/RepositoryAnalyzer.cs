global using Finding = (Microsoft.CodeAnalysis.Location At, string Message);
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

public abstract class RepositoryAnalyzer(string id, string title) : DiagnosticAnalyzer
{
    private readonly DiagnosticDescriptor _rule = new(id, title, "{0}", "Design", DiagnosticSeverity.Error, isEnabledByDefault: true,
        customTags: [WellKnownDiagnosticTags.CompilationEnd, WellKnownDiagnosticTags.NotConfigurable]);

    public sealed override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(_rule);

    public sealed override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Analyze);
        context.RegisterCompilationStartAction(Start);
    }

    protected virtual IEnumerable<Finding> Unwired => [];

    protected abstract IEnumerable<Finding> Findings(Repository repo);

    protected virtual NameUseRule? Uses(Repository repo) => null;

    private Diagnostic Report(Finding finding) => Diagnostic.Create(_rule, finding.At, finding.Message);

    private void Analyze(CompilationAnalysisContext context)
    {
        var repo = Repository.Of(context.Options, context.Compilation, context.CancellationToken);
        try { (repo is null ? Unwired : Findings(repo)).ToList().ForEach(f => context.ReportDiagnostic(Report(f))); }
        catch (RuleDataException e) { context.ReportDiagnostic(Report((e.Location, e.Message))); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            context.ReportDiagnostic(Report((Location.None, $"the rule failed on its data: {e.GetType().Name}: {e.Message}")));
        }
    }

    private void Start(CompilationStartAnalysisContext start)
    {
        if (Repository.Of(start.Options, start.Compilation, start.CancellationToken) is not { } repo || Readable(repo) is not { } rule) return;
        start.RegisterSemanticModelAction(context =>
            rule.Findings(context.SemanticModel, context.CancellationToken).ToList().ForEach(f => context.ReportDiagnostic(Report(f))));
    }

    private NameUseRule? Readable(Repository repo)
    {
        try { return Uses(repo); }
        catch (RuleDataException) { return null; }
    }
}

internal static class Place
{
    public static Location Of(SyntaxTree tree, int index) => Location.Create(tree, new TextSpan(index, 0));

    public static Location Of(AdditionalText file, SourceText text, int index) =>
        Location.Create(file.Path, new TextSpan(index, 0), text.Lines.GetLinePositionSpan(new TextSpan(index, 0)));

    public static Location OfLine(AdditionalText file, SourceText text, int line) => Of(file, text, text.Lines[line - 1].Start);
}
