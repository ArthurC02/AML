using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0002: every file of a project under src/ has exactly one file-scoped Aml.&lt;Root&gt;.&lt;Name&gt; namespace, no using after
/// it, and that namespace is its folder (Aml.Services/Cases/X.cs declares Aml.Services.Cases); every #if branch is checked. A
/// type of the root namespace would be visible to every file of the project by its simple name, so no file declares it. A
/// host's composition root (Program.cs at its root) names every folder: top-level statements, no namespace, no type but public partial class Program.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0002";
    public const string Core = "src/Aml.Core/";
    public const string Contracts = "src/Aml.Contracts/";
    public const string Services = "src/Aml.Services/";
    public const string Infra = "src/Aml.Infra/";
    public const string Hosting = "src/Aml.Hosting/";
    public const string Api = "src/Aml.Api/";
    public const string Platform = "src/Aml.Platform/";
    public const string CompositionRoot = "Program.cs";
    private static readonly (string Project, string Root)[] Roots =
        [(Core, "Core"), (Contracts, "Contracts"), (Services, "Services"), (Infra, "Infra"), (Hosting, "Hosting"), (Api, "Api"), (Platform, "Platform")];
    private static readonly string[] Hosts = [Api, Platform];
    private static readonly Regex NamespaceKeyword = new($"{KeywordStart}namespace{KeywordEnd}");
    private static readonly Regex ProgramDeclaration = new($@"{KeywordStart}public\s+partial\s+class\s+Program\s*;");
    private static readonly Regex TypeKeyword = new($"{KeywordStart}(?:class|struct|record|enum|interface|delegate){KeywordEnd}");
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
            var violation = Hosts.Contains(repo.Project) && path == repo.Project + CompositionRoot
                ? CompositionRootViolation(code)
                : Violation(code, root) ?? Folder(code, root, path.Substring(repo.Project.Length));
            if (violation is { } v) context.At(Rule, Report.At(tree, v.Index), $"{path}: {v.Message}");
        }
    }

    public static (string Message, int Index)? CompositionRootViolation(string code)
    {
        if (NamespaceKeyword.Match(code) is { Success: true } n)
            return ($"the composition root {CompositionRoot} is top-level statements and declares no namespace.", n.Index);
        var rest = ProgramDeclaration.Replace(code, m => new string(' ', m.Length), 1);
        return TypeKeyword.Match(rest) is { Success: true } t
            ? ($"the composition root {CompositionRoot} declares no type but public partial class Program;.", t.Index)
            : null;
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
