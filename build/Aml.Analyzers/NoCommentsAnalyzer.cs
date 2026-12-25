using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoCommentsAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0001";
    private const string Message = "a comment: say it in a name or in docs/";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "The source has no comments");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        var ct = context.CancellationToken;
        var compiled = repo.Sources(repo.Project).SelectMany(s => Comments(s.Tree, ct), (s, at) => Report.At(s.Tree, at));
        var own = repo.Files("build/", ".cs").Select(f => (f.File, Text: f.File.GetText(ct)!))
            .SelectMany(f => Comments(CSharpSyntaxTree.ParseText(f.Text, cancellationToken: ct), ct), (f, at) => Report.At(f.File, f.Text, at));
        foreach (var at in compiled.Concat(own)) context.At(Rule, at, Message);
    }

    private static IEnumerable<int> Comments(SyntaxTree tree, CancellationToken cancellationToken) =>
        tree.GetRoot(cancellationToken).DescendantTrivia(descendIntoTrivia: true).Where(IsComment).Select(t => t.FullSpan.Start);

    private static bool IsComment(SyntaxTrivia trivia) => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
        or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;
}
