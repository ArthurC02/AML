using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NestingDepthAnalyzer() : RepositoryAnalyzer("AML0010", "Nesting depth")
{
    protected override IEnumerable<Finding> Findings(Repository repo) =>
        repo.IsProduct
            ? repo.Sources().SelectMany(s => s.Tree.GetRoot(repo.Cancellation).DescendantNodes()).Where(n => IsLevel(n) && n.Ancestors().Any(IsLevel))
                .Select(n => n.GetFirstToken()).Select(k => (k.GetLocation(), $"{k.Text} stands inside another control statement: one level is the limit"))
            : [];

    private static bool IsLevel(SyntaxNode node) => node switch
    {
        IfStatementSyntax => node.Parent is not ElseClauseSyntax,
        UsingStatementSyntax => node.Parent is not UsingStatementSyntax,
        ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax => true,
        SwitchStatementSyntax or TryStatementSyntax or LockStatementSyntax => true,
        _ => false,
    };
}
