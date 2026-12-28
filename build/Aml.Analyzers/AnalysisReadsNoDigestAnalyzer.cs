using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AnalysisReadsNoDigestAnalyzer() : RepositoryAnalyzer("AML0013", "Analysis reads no digest")
{
    private const string RuleFileName = "analysis-reads-no-digest.txt";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var rules = repo.Rules(RuleFileName);
        rules.OnlyKeys("folder", "input", "name", "member", "analysis", "parameter", "service");
        var types = rules.Values("name").Select(n => n.Substring(n.LastIndexOf('.') + 1));
        var members = rules.Keyed("member").Select(m => rules.Fields(m.Row, 3)[2]);
        var digest = new Regex($@"\b(?:{string.Join("|", types)})\b|\.\s*(?:{string.Join("|", members)})\b");
        var deciding = repo.Sources().Where(s => rules.Values("folder").Any(f => s.Path.StartsWith(f + "/", StringComparison.Ordinal)) || rules.Values("input").Contains(s.Path));
        var services = from s in repo.Sources()
                       where rules.Values("service").Contains(s.Path)
                       let message = Service(CSharpText.Mask(repo.Text(s.Tree)))
                       where message is not null
                       select (Place.Of(s.Tree, 0), $"{s.Path}: {message}");
        return repo.Matches(deciding, digest).Concat(services).Concat(Gone(repo, rules)).Concat(repo.IsCore ? Taken(repo, rules) : []);
    }

    private static IEnumerable<Finding> Gone(Repository repo, RuleFile rules)
    {
        var core = repo.Compilation;
        var files = rules.Keyed("input").Concat(rules.Keyed("service")).Where(i => repo.Missing(i.Value)).Select(i => (i.Row, $"{i.Value}: no such file"));
        var folders = rules.Keyed("folder").Where(f => repo.MissingFolder(f.Value + "/")).Select(f => (f.Row, $"{RuleFileName}: {f.Value} holds no compiled file"));
        var types = rules.Keyed("name").Concat(rules.Keyed("parameter")).Where(n => repo.IsCore && core.GetTypeByMetadataName(n.Value) is null)
            .Select(n => (n.Row, $"{RuleFileName}: Aml.Core declares no type {n.Value}"));
        var members = rules.Keyed("member").Select(m => (m.Row, Fields: rules.Fields(m.Row, 3)))
            .Where(m => repo.IsCore && core.GetTypeByMetadataName(m.Fields[1])?.GetMembers(m.Fields[2]).Any() != true)
            .Select(m => (m.Row, $"{RuleFileName}: Aml.Core declares no {m.Fields[1]}.{m.Fields[2]}"));
        return files.Concat(folders).Concat(types).Concat(members).Select(g => (rules.At(g.Row), g.Item2 + ": update its row"));
    }

    private static IEnumerable<Finding> Taken(Repository repo, RuleFile rules)
    {
        var analysis = new AnalysisMethod(repo.Compilation, rules);
        var taken = analysis.Taken.ToList();
        return taken.Count == 0
            ? [(analysis.At, $"{analysis.Name} takes nothing: update {RuleFileName}")]
            : taken.Where(t => rules.Values("parameter").Contains(t.OriginalDefinition.ToDisplayString())).Select(t => (analysis.At, $"{analysis.Name} takes {t.Name}"));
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
