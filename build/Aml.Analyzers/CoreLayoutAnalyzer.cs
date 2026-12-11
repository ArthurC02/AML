using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0002: every Aml.Core, Aml.Services and Aml.Infra file has exactly one file-scoped Aml.&lt;Root&gt;.&lt;Name&gt; namespace,
/// no using after it, and that namespace is its folder (Aml.Services/Cases/X.cs declares Aml.Services.Cases). Every #if
/// branch is checked, even when inactive. A type of the root namespace would be visible to every file of the project by its
/// simple name, so no file declares it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0002";
    public const string Core = "src/Aml.Core/";
    public const string Services = "src/Aml.Services/";
    public const string Infra = "src/Aml.Infra/";
    private static readonly (string Project, string Root)[] Roots = [(Core, "Core"), (Services, "Services"), (Infra, "Infra")];
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "File layout");

    private const string IdentifierCharacters = @"\w\p{Nl}\p{Cf}";
    private const string Identifier = $@"@?(?:[{IdentifierCharacters}]|\\(?:u[0-9A-Fa-f]{{4}}|U[0-9A-Fa-f]{{8}}))+";
    private const string KeywordStart = $@"(?<![{IdentifierCharacters}@])";
    private const string KeywordEnd = $@"(?![{IdentifierCharacters}\\])";
    private static readonly Regex LayoutToken = new(@"(?<![^\r\n])[^\S\r\n]*#[^\S\r\n]*(?<branch>if|elif|else|endif)?\b[^\r\n]*|"
        + $@"{KeywordStart}(?<keyword>namespace|using){KeywordEnd}|[{{}}()[\]]");
    private static readonly Dictionary<string, Regex> FileScopedNamespace = Roots.ToDictionary(r => r.Root,
        r => new Regex($@"\Gnamespace\s*@?Aml\s*\.\s*@?{r.Root}(?:\s*\.\s*{Identifier})+\s*;"));
    private static readonly Regex DeclaredNamespace = new($@"{KeywordStart}namespace\s+(?<name>{Identifier}(?:\s*\.\s*{Identifier})*)\s*;");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (Roots.Where(r => r.Project == repo.Project).Select(r => r.Root).FirstOrDefault() is not { } root) return;
        foreach (var (path, tree) in repo.Sources(repo.Project))
        {
            var code = CSharpText.Mask(tree.GetText(context.CancellationToken).ToString());
            if ((Violation(code, root) ?? Folder(code, root, path.Substring(repo.Project.Length))) is { } violation)
                context.At(Rule, Report.At(tree, violation.Index), $"{path}: {violation.Message}");
        }
    }

    /// <summary>The one namespace a valid layout declares, against the file's folder under the project.</summary>
    public static (string Message, int Index)? Folder(string code, string root, string pathInProject)
    {
        var slash = pathInProject.LastIndexOf('/');
        var expected = $"Aml.{root}" + (slash < 0 ? "" : "." + pathInProject.Substring(0, slash).Replace('/', '.'));
        var declared = DeclaredNamespace.Match(code);
        var name = Regex.Replace(declared.Groups["name"].Value, @"[\s@]", "");
        return name == expected ? null : ($"namespace {name} is not its folder's, {expected}.", declared.Index);
    }

    public static (string Message, int Index)? Violation(string code, string root = "Core")
    {
        var namespaceError = $"expected exactly one file-scoped Aml.{root}.<Name> namespace.";
        var seenNamespace = false;
        var depth = 0;
        // Each branch is read from the same depth; the shallowest path is kept after the join.
        var branches = new Stack<(int Start, int Min, bool HasElse)>();
        foreach (Match token in LayoutToken.Matches(code))
        {
            var branch = token.Groups["branch"].Value;
            if (branch.Length > 0)
            {
                depth = Branch(branches, branch, depth);
                continue;
            }
            if (token.Value is "{" or "(" or "[") { depth++; continue; }
            if (token.Value is "}" or ")" or "]") { depth--; continue; }
            if (depth != 0) continue;
            var keyword = token.Groups["keyword"].Value;
            if (keyword == "namespace" && (seenNamespace || !FileScopedNamespace[root].IsMatch(code, token.Index))) return (namespaceError, token.Index);
            if (keyword == "namespace") seenNamespace = true;
            // Inside a member body, using can be a resource statement; at file scope it is an import.
            if (keyword == "using" && seenNamespace) return ("using directives must precede the namespace.", token.Index);
        }
        return seenNamespace ? null : (namespaceError, 0);
    }

    private static int Branch(Stack<(int Start, int Min, bool HasElse)> branches, string branch, int depth)
    {
        if (branch == "if")
        {
            branches.Push((depth, int.MaxValue, false));
            return depth;
        }
        var previous = branches.Pop();
        if (branch is "elif" or "else")
        {
            branches.Push((previous.Start, Math.Min(previous.Min, depth), branch == "else"));
            return previous.Start;
        }
        depth = Math.Min(depth, previous.Min);
        return previous.HasElse ? depth : Math.Min(depth, previous.Start);
    }
}
