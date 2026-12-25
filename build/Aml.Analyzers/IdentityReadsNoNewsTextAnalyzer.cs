using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IdentityReadsNoNewsTextAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0014";
    public const string RuleFileName = "identity-reads-no-news-text.txt";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "Identity reads no news text");

    private static readonly Regex TextRead = new(
        @"\bNewsIdentifiers\s*\.\s*Read\s*\(|\bStatedAges\s*\.\s*Find(?:All|Both)\s*\(|\bNewsStated\s*\.\s*Read\s*\(|\bRoleAChildCannotHold\s*\(|\b(?:IdentifierItem|IdentifiersAfterName|IdentifiersBeforeName|JudgmentPartyLines|EngagedOccupation|CollectedIdentifiers|SentenceAges|StatedAgeForms|StatedAgeWording|StatedAgeValue|UnreadAges|ImplausibleAgeAtDatedDocument|ImplausibleAgeWords|SearchedNameForms|WholeMentions)\b");

    private static readonly Regex TextMember = new(@"\.\s*Text\b|\bText\s*:");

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
        rules.OnlyKeys("folder", "adapter", "allow");
        var (folderRow, folder) = rules.One("folder");
        if (!repo.InProject(folder + "/") || repo.MissingFolder(folder + "/")) throw rules.Error(rules.At(folderRow), $"{folder} holds no file of Aml.Core");
        folder += "/";
        var (adapterRow, adapter) = rules.One("adapter");
        if (!repo.Sources(adapter).Any(f => f.Path == adapter)) throw rules.Error(rules.At(adapterRow), $"{adapter}: no such file of Aml.Core");
        var allowed = AllowedLines.Read(rules);
        foreach (var (path, tree) in repo.Sources(folder).Where(f => f.Path != adapter))
        {
            var source = tree.GetText(context.CancellationToken).ToString();
            var code = CSharpText.Mask(source);
            foreach (Match m in TextRead.Matches(code))
                context.At(Rule, Report.At(tree, m.Index), $"{path}: {m.Value}");
            foreach (Match m in TextMember.Matches(code))
                if (!allowed.Allows(path, CSharpText.LineText(source, m.Index)))
                    context.At(Rule, Report.At(tree, m.Index), $"{path}: {CSharpText.LineText(source, m.Index)}");
        }
        foreach (var row in allowed.Unused)
            context.At(Rule, rules.At(row), $"allowed line no longer found: {row.Text}");
    }
}

public sealed class AllowedLines
{
    private readonly List<(RuleRow Row, string File, string Line)> _rows;
    private readonly HashSet<RuleRow> _used = [];

    private AllowedLines(List<(RuleRow, string, string)> rows) => _rows = rows;

    public static AllowedLines Read(RuleFile rules) => new(rules.Keyed("allow").Select(k =>
    {
        var (file, line) = rules.Split(k.Row, k.Value, ": ");
        return (k.Row, file, line);
    }).ToList());

    public bool Allows(string path, string line)
    {
        var row = _rows.FirstOrDefault(a => path.EndsWith("/" + a.File, StringComparison.Ordinal) && line.IndexOf(a.Line, StringComparison.Ordinal) >= 0);
        if (row.Row is null) return false;
        _used.Add(row.Row);
        return true;
    }

    public IEnumerable<RuleRow> Unused => _rows.Select(r => r.Row).Where(r => !_used.Contains(r));
}
