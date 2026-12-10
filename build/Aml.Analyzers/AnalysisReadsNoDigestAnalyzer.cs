using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0013: a news digest is explanation only and reaches no decision (watchlist-and-adverse-information.md#news-digest,
/// platform-contract.md#operations). From Rules/analysis-reads-no-digest.txt: the deciding folders and inputs name no
/// digest, no digest reading and no news model readout; the analysis takes none of the parameter types; and the case
/// service gives the analysis the stage readings alone (its <c>var stages = …;</c> takes <c>.Stage</c> and no digest, and
/// <c>CaseAnalyzer.Analyze(input, asOf, stages, …)</c>). Read over the text with comments and literals masked; a digest
/// passed under another name or a deciding file added elsewhere is not seen.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AnalysisReadsNoDigestAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0013";
    public const string RuleFileName = "analysis-reads-no-digest.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Analysis reads no digest");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsProduct) return;
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("folder", "input", "name", "member", "analysis", "parameter", "service");
        var members = rules.Keyed("member").Select(m => (m.Row, Type: rules.Fields(m.Row, 3)[1], Member: rules.Fields(m.Row, 3)[2])).ToList();
        var names = rules.Values("name").Select(n => n.Substring(n.LastIndexOf('.') + 1));
        var digest = new Regex($@"\b(?:{string.Join("|", names)})\b|\.\s*(?:{string.Join("|", members.Select(m => m.Member))})\b");
        var folders = rules.Values("folder").Select(f => f + "/").ToList();
        var inputs = rules.Keyed("input").ToList();
        var compiled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, tree) in repo.Sources(repo.Project))
        {
            compiled.Add(path);
            if (!folders.Any(f => path.StartsWith(f, StringComparison.Ordinal)) && !inputs.Any(i => i.Value == path)) continue;
            foreach (Match m in digest.Matches(CSharpText.Mask(tree.GetText(context.CancellationToken).ToString())))
                context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value}");
        }
        foreach (var (row, path) in inputs.Concat(rules.Keyed("service")).Where(i => repo.Missing(i.Value, compiled)))
            context.At(Rule, rules.At(row), $"{path}: no such file: update its row");
        foreach (var (row, folder) in rules.Keyed("folder").Where(f => repo.MissingFolder(f.Value + "/")))
            context.At(Rule, rules.At(row), $"{RuleFileName}: {folder} holds no compiled file: update its row");
        foreach (var (path, tree) in repo.Sources(repo.Project).Where(f => rules.Values("service").Contains(f.Path)))
            if (Service(CSharpText.Mask(tree.GetText(context.CancellationToken).ToString())) is { } message)
                context.At(Rule, Report.At(tree, 0), $"{path}: {message}");
        if (!repo.IsCore) return;
        foreach (var (row, type) in rules.Keyed("name").Concat(rules.Keyed("parameter")).Where(n => context.Compilation.GetTypeByMetadataName(n.Value) is null))
            context.At(Rule, rules.At(row), $"{RuleFileName}: Aml.Core declares no type {type}: update its row");
        foreach (var (row, type, member) in members.Where(m => context.Compilation.GetTypeByMetadataName(m.Type)?.GetMembers(m.Member).Any() != true))
            context.At(Rule, rules.At(row), $"{RuleFileName}: Aml.Core declares no {type}.{member}: update its row");
        var (analyzer, method, analysisRow) = Members.Analysis(context.Compilation, rules);
        foreach (var message in Taken(analyzer, method, new HashSet<string>(rules.Values("parameter"), StringComparer.Ordinal)))
            context.At(Rule, analyzer.Locations.FirstOrDefault() ?? rules.At(analysisRow), message);
    }

    public static IEnumerable<string> Taken(INamedTypeSymbol analyzer, string method, ISet<string> digestTypes)
    {
        var taken = Members.PublicStaticMethods(analyzer, method).SelectMany(m => m.Parameters).SelectMany(p => Members.Within(p.Type)).ToList();
        if (taken.Count == 0) yield return $"{analyzer.Name}.{method} takes nothing: update {RuleFileName}";
        foreach (var t in taken.Where(t => digestTypes.Contains(t.OriginalDefinition.ToDisplayString())))
            yield return $"{analyzer.Name}.{method} takes {t.Name}";
    }

    public static string? Service(string code)
    {
        var stages = Regex.Match(code, @"var stages = [^;]*;");
        var analyze = Regex.Match(code, @"CaseAnalyzer\.Analyze\(([^;]*)\);");
        if (!stages.Success || !analyze.Success) return "expected var stages = …; and CaseAnalyzer.Analyze(…);";
        if (stages.Value.IndexOf(".Stage", StringComparison.Ordinal) < 0 || stages.Value.IndexOf("Digest", StringComparison.Ordinal) >= 0)
            return $"the analysis takes the stage readings alone: {stages.Value}";
        return Regex.IsMatch(analyze.Groups[1].Value.Trim(), "^input, asOf, stages,") ? null : $"the analysis takes input, asOf, stages first: {analyze.Value}";
    }
}
