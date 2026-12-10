using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0008: a file may not name a Core namespace its part has no business with (the platform and the contracts decide
/// nothing about a customer; the job dispatcher, the search and the hosts' shared project name no later Context): no file
/// under a row's path (Rules/deciding-names.txt), its project file included, names the row's Core namespace by a using or a
/// qualified name. Read as AML0006 reads; the project file as written. Screening.Stage is the public text reading, not
/// Screening.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DecidingNamesAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0008";
    public const string RuleFileName = "deciding-names.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "No deciding namespace named");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(Report.Guarded(Rule, Analyze));
    }

    public static Regex Pattern(string name) => new($@"(?<![\w.@])(?:global\s*::\s*)?(?:@?Aml\s*\.\s*)?@?Core\s*\.\s*@?{name}\b(?!\s*\.\s*@?Stage\b)");

    private static void Analyze(CompilationAnalysisContext context, Repository repo)
    {
        // A row is read in the project holding its path; Aml.Core, which sees every project file, answers for the file and each row.
        if (!repo.IsCore && !repo.Files(Repository.RulesFolder + RuleFileName, "").Any()) return;
        var rules = repo.Rules(RuleFileName);
        rules.AllFields(2);
        foreach (var row in rules.Rows.Where(r => repo.IsCore))
        {
            if (!repo.SourceProjects().Any(p => row.Fields[0].StartsWith(p, System.StringComparison.Ordinal)))
                context.At(Rule, rules.At(row), $"{RuleFileName}: no project under src/ holds {row.Fields[0]}");
            if (!repo.HasNamespace("Aml.Core." + row.Fields[1]))
                context.At(Rule, rules.At(row), $"{RuleFileName}: Aml.Core.{row.Fields[1]} is no namespace of Aml.Core");
        }
        foreach (var row in rules.Rows.Where(r => repo.InProject(r.Fields[0])))
        {
            var (prefix, name) = (row.Fields[0], row.Fields[1]);
            if (repo.MissingFolder(prefix) && !repo.Files(prefix, ".csproj").Any())
                context.At(Rule, rules.At(row), $"{RuleFileName}: {prefix} holds no compiled file");
            var pattern = Pattern(name);
            foreach (var (path, tree) in repo.Sources(prefix))
                if (pattern.Match(CSharpText.MaskKeepingHoles(tree.GetText(context.CancellationToken).ToString())) is { Success: true } m)
                    context.At(Rule, Report.At(tree, m.Index), $"{path} names Aml.Core.{name}: {m.Value}");
            foreach (var (path, file) in repo.Files(prefix, ".csproj").Where(f => repo.InProject(f.Path)))
                if (file.GetText(context.CancellationToken) is { } text && pattern.Match(text.ToString()) is { Success: true } m)
                    context.At(Rule, Report.At(file, text, m.Index), $"{path} names Aml.Core.{name}: {m.Value}");
        }
    }
}
