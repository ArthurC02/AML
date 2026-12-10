using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0010: nested if/for is a modelling failure (the user's rule): code under src/ nests no control statement deeper than
/// the limit (Rules/nesting-depth.txt). The files that nest deeper today are a ratchet of counts, methods one level over the
/// limit and two or more over, that may only be lowered, row by row, as the code is remodelled: a count above its row fails
/// at each deep method, a count below it or a row without its file fails at the row. Measured by <see cref="NestingDepth"/>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NestingDepthAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0010";
    public const string RuleFileName = "nesting-depth.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Nesting depth");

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
        var (limitRow, limitValue) = rules.One("limit");
        var limit = rules.Number(limitRow, limitValue);
        var rows = rules.Rows.Where(r => r.Fields[0] != "limit").ToList();
        foreach (var r in rows)
            foreach (var n in rules.Fields(r, 3).Skip(1)) rules.Number(r, n);
        rules.Distinct(rows, r => r.Fields[0]);
        var ratchet = rows.ToDictionary(r => r.Fields[0], r => r, StringComparer.Ordinal);
        var compiled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, tree) in repo.Sources(repo.Project))
        {
            compiled.Add(path);
            var deep = NestingDepth.Measure(tree.GetText(context.CancellationToken).ToString()).Where(m => m.Depth > limit).ToList();
            var counts = (One: deep.Count(m => m.Depth == limit + 1), More: deep.Count(m => m.Depth > limit + 1));
            (int One, int More) allowed = ratchet.TryGetValue(path, out var row) ? (Count(row, 1), Count(row, 2)) : (0, 0);
            if (counts == allowed) continue;
            var lines = tree.GetText(context.CancellationToken).Lines;
            if (counts.One > allowed.One || counts.More > allowed.More)
                foreach (var m in deep)
                    context.At(Rule, Location.Create(tree, lines[Math.Min(m.Line, lines.Count) - 1].Span),
                        $"{path}: {m.Name} nests {m.Depth} deep; the file has {counts.One} methods at {limit + 1} and {counts.More} deeper, its row allows {allowed.One} and {allowed.More}");
            else
                context.At(Rule, rules.At(row!), $"{path}: {counts.One} methods at {limit + 1} and {counts.More} deeper, fewer than the row's {allowed.One} and {allowed.More}: lower its row");
        }
        foreach (var row in ratchet.Values.Where(r => repo.Missing(r.Fields[0], compiled)))
            context.At(Rule, rules.At(row), $"{row.Fields[0]}: no such file: remove its row");
    }

    private static int Count(RuleRow row, int field) => int.Parse(row.Fields[field], CultureInfo.InvariantCulture);
}
