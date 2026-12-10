using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0002: every Aml.Core file has exactly one file-scoped Aml.Core.&lt;Name&gt; namespace and no using after it. Every #if
/// branch is checked, even when inactive. A type of the root namespace Aml.Core would be visible to every Core file by its
/// simple name, so no file declares it.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreLayoutAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0002";
    public const string Core = "src/Aml.Core/";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Core file layout");

    private const string IdentifierCharacters = @"\w\p{Nl}\p{Cf}";
    private const string Identifier = $@"@?(?:[{IdentifierCharacters}]|\\(?:u[0-9A-Fa-f]{{4}}|U[0-9A-Fa-f]{{8}}))+";
    private const string KeywordStart = $@"(?<![{IdentifierCharacters}@])";
    private const string KeywordEnd = $@"(?![{IdentifierCharacters}\\])";
    private static readonly Regex LayoutToken = new(@"(?<![^\r\n])[^\S\r\n]*#[^\S\r\n]*(?<branch>if|elif|else|endif)?\b[^\r\n]*|"
        + $@"{KeywordStart}(?<keyword>namespace|using){KeywordEnd}|[{{}}()[\]]");
    private static readonly Regex FileScopedCoreNamespace = new($@"\Gnamespace\s*@?Aml\s*\.\s*@?Core(?:\s*\.\s*{Identifier})+\s*;");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (repo.Project != Core) return;
        foreach (var (path, tree) in repo.Sources(Core))
            if (Violation(CSharpText.Mask(tree.GetText(context.CancellationToken).ToString())) is { } violation)
                context.At(Rule, Report.At(tree, violation.Index), $"{path}: {violation.Message}");
    }

    public static (string Message, int Index)? Violation(string code)
    {
        const string namespaceError = "expected exactly one file-scoped Aml.Core.<Name> namespace.";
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
            if (keyword == "namespace" && (seenNamespace || !FileScopedCoreNamespace.IsMatch(code, token.Index))) return (namespaceError, token.Index);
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
