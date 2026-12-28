using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreLayoutAnalyzer() : RepositoryAnalyzer("AML0002", "File layout")
{
    private const string Program = "public partial class Program;";
    private static readonly string[] CompositionRoots = ["src/Aml.Api/Program.cs", "src/Aml.Platform/Program.cs"];

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var files = repo.Sources().Select(s => (s.Path, Root: (CompilationUnitSyntax)s.Tree.GetRoot(repo.Cancellation))).ToList();
        return from file in files
               let broken = CompositionRoots.Contains(file.Path) ? CompositionRoot(file.Root) : Layout(file.Root, repo.ProjectName, file.Path.Substring(repo.Project.Length))
               where broken is not null
               select (broken.Value.At, $"{file.Path}: {broken.Value.Message}");
    }

    private static Finding? CompositionRoot(CompilationUnitSyntax root)
    {
        if (root.Members.OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault() is { } ns)
            return (ns.GetLocation(), "the composition root Program.cs is top-level statements and declares no namespace.");
        var types = root.Members.Where(m => m is not GlobalStatementSyntax).ToList();
        types.Remove(types.FirstOrDefault(t => t.ToString() == Program));
        return types.Count == 0 ? null : (types[0].GetLocation(), $"the composition root Program.cs declares no type but {Program}.");
    }

    private static Finding? Layout(CompilationUnitSyntax root, string project, string pathInProject)
    {
        var namespaces = root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<BaseNamespaceDeclarationSyntax>().ToList();
        var other = namespaces.Where((n, i) => i > 0 || n is not FileScopedNamespaceDeclarationSyntax || !Name(n).StartsWith(project + ".", StringComparison.Ordinal)).ToList();
        if (namespaces.Count == 0 || other.Count > 0)
            return (other.FirstOrDefault()?.GetLocation() ?? Place.Of(root.SyntaxTree, 0), $"expected exactly one file-scoped {project}.<Name> namespace.");
        if (namespaces[0].Usings.FirstOrDefault() is { } late) return (late.GetLocation(), "using directives must precede the namespace.");
        var path = $"{project}/{pathInProject}";
        var folder = path.Substring(0, path.LastIndexOf('/')).Replace('/', '.');
        return Name(namespaces[0]) == folder ? null : (namespaces[0].GetLocation(), $"namespace {Name(namespaces[0])} is not its folder's, {folder}.");
    }

    private static string Name(BaseNamespaceDeclarationSyntax ns) => string.Concat(ns.Name.DescendantTokens().Select(t => t.ValueText));
}
