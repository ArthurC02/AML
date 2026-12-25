using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SourceConditionsReadNoNewsTextAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0015";
    public const string RuleFileName = "source-conditions-read-no-news-text.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Source conditions read no news text");

    private static readonly Regex TextRead = new(
        @"\b(?:NewsStages|LegalStageReading|StageVote|SecondLook\w*|QuoteGrounding|IStageReader|IStageSecondLook|TextFolding|TextSpacing|CjkText|NewsDigests|NewsNames|NameCandidates|NameOccurrences|AnonymisedForms|NewsRoles|SentenceText|Regex)\b"
        + @"|\.\s*Read\s*\(|\.\s*Text\b|\bText\s*:");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        if (!repo.IsCore) return;
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("file", "allow");
        var deciding = rules.Keyed("file").ToList();
        if (deciding.Count == 0) throw rules.Error(rules.Start, "no \"file\" row");
        var allowed = AllowedLines.Read(rules);
        var compiled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (path, tree) in repo.Sources(repo.Project).Where(f => deciding.Any(d => d.Value == f.Path)))
        {
            compiled.Add(path);
            var source = tree.GetText(context.CancellationToken).ToString();
            foreach (Match m in TextRead.Matches(CSharpText.Mask(source)))
                if (!allowed.Allows(path, CSharpText.LineText(source, m.Index)))
                    context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value} in {CSharpText.LineText(source, m.Index)}");
        }
        foreach (var (row, path) in deciding.Where(d => !compiled.Contains(d.Value)))
            context.At(Rule, rules.At(row), $"{path}: no such file: update its row");
        foreach (var row in allowed.Unused)
            context.At(Rule, rules.At(row), $"allowed line no longer found: {row.Text}");
    }
}
