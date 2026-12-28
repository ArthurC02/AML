using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DecidingNamesAnalyzer() : RepositoryAnalyzer("AML0008", "No deciding namespace named")
{
    private const string RuleFileName = "deciding-names.txt";

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsCore && !repo.HasRules(RuleFileName)) return [];
        var rules = repo.Rules(RuleFileName);
        var rows = rules.Rows.Select(r => (Row: r, Prefix: rules.Fields(r, 2)[0], Name: r.Fields[1])).ToList();
        var own = rows.Where(r => repo.InProject(r.Prefix)).ToList();
        return rows.Where(r => repo.IsCore && repo.InNoProject(r.Prefix)).Select(r => (r.Row, $"no project under src/ holds {r.Prefix}"))
            .Concat(rows.Where(r => repo.IsCore && !repo.HasNamespace("Aml.Core." + r.Name)).Select(r => (r.Row, $"Aml.Core.{r.Name} is no namespace of Aml.Core")))
            .Concat(own.Where(r => repo.MissingFolder(r.Prefix) && !repo.Files(r.Prefix, ".csproj").Any()).Select(r => (r.Row, $"{r.Prefix} holds no compiled file")))
            .Select(r => (rules.At(r.Row), $"{RuleFileName}: {r.Item2}"))
            .Concat(own.SelectMany(r => Named(repo, r.Prefix, r.Name)));
    }

    private static IEnumerable<Finding> Named(Repository repo, string prefix, string name)
    {
        var pattern = new Regex($@"(?<![\w.@])(?:global\s*::\s*)?(?:@?Aml\s*\.\s*)?@?Core\s*\.\s*@?{name.Replace(".", @"\s*\.\s*@?")}\b");
        var sources = repo.Sources(prefix).Select(s => (s.Path, Match: pattern.Match(CSharpText.MaskKeepingHoles(repo.Text(s.Tree))), At: (Func<int, Location>)(i => Place.Of(s.Tree, i))));
        var projects = repo.Files(prefix, ".csproj").Select(f => (f.Path, f.File, Text: f.File.GetText(repo.Cancellation)!))
            .Select(f => (f.Path, Match: pattern.Match(f.Text.ToString()), At: (Func<int, Location>)(i => Place.Of(f.File, f.Text, i))));
        return sources.Concat(projects).Where(f => f.Match.Success).Select(f => (f.At(f.Match.Index), $"{f.Path} names Aml.Core.{name}: {f.Match.Value}"));
    }
}
