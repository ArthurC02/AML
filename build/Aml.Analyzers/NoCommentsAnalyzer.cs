using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoCommentsAnalyzer() : RepositoryAnalyzer("AML0001", "The source has no comments and no pragma silences a rule of ours")
{
    private const string Comment = "a comment: say it in a name or in docs/";
    private const string Silencing = "a pragma silences a rule of ours: give the place a suppression attribute with its reason";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        var ct = repo.Cancellation;
        var compiled = repo.Sources().SelectMany(s => Found(s.Tree, ct), (s, f) => (Place.Of(s.Tree, f.At), f.Message));
        var own = repo.Files("build/", ".cs").Select(f => (f.File, Text: f.File.GetText(ct)!))
            .SelectMany(f => Found(CSharpSyntaxTree.ParseText(f.Text, cancellationToken: ct), ct), (f, found) => (Place.Of(f.File, f.Text, found.At), found.Message));
        return compiled.Concat(own);
    }

    private static IEnumerable<(int At, string Message)> Found(SyntaxTree tree, CancellationToken cancellationToken) =>
        tree.GetRoot(cancellationToken).DescendantTrivia(descendIntoTrivia: true).Where(t => IsComment(t) || IsSilencing(t))
            .Select(t => (t.FullSpan.Start, IsComment(t) ? Comment : Silencing));

    private static bool IsComment(SyntaxTrivia trivia) => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia
        or SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;

    private static bool IsSilencing(SyntaxTrivia trivia) => trivia.GetStructure() is PragmaWarningDirectiveTriviaSyntax pragma
        && pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword)
        && (pragma.ErrorCodes.Count == 0 || pragma.ErrorCodes.Any(code => IsOurs(code.ToString().Trim('"'))));

    private static bool IsOurs(string id) => id.StartsWith("AML", StringComparison.OrdinalIgnoreCase) || id.ToUpperInvariant() is "S104" or "S138";
}
