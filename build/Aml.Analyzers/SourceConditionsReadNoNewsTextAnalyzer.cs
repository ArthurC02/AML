using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SourceConditionsReadNoNewsTextAnalyzer() : RepositoryAnalyzer("AML0015", "Source conditions read no news text")
{
    private static readonly Regex TextRead = new(
        @"\b(?:NewsStages|LegalStageReading|StageVote|SecondLook\w*|QuoteGrounding|IStageReader|IStageSecondLook|TextFolding|TextSpacing|CjkText|NewsDigests|NewsNames|NameCandidates|NameOccurrences|AnonymisedForms|NewsRoles|SentenceText|Regex)\b"
        + @"|\.\s*Read\s*\(|\.\s*Text\b|\bText\s*:");

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsCore) return [];
        var rules = repo.Rules("source-conditions-read-no-news-text.txt");
        rules.OnlyKeys("file", "allow");
        var deciding = rules.Keyed("file").ToList();
        if (deciding.Count == 0) throw rules.Error(rules.Start, "no \"file\" row");
        return new AllowedLines(rules).Findings(repo, repo.Sources().Where(f => deciding.Any(d => d.Value == f.Path)), TextRead)
            .Concat(deciding.Where(d => !repo.InProject(d.Value) || repo.Missing(d.Value)).Select(d => (rules.At(d.Row), $"{d.Value}: no such file: update its row")));
    }
}
