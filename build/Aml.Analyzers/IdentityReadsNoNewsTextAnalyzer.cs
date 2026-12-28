using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IdentityReadsNoNewsTextAnalyzer() : RepositoryAnalyzer("AML0014", "Identity reads no news text")
{
    private static readonly Regex TextRead = new(
        @"\bNewsIdentifiers\s*\.\s*Read\s*\(|\bStatedAges\s*\.\s*(?:FindStatedAge|Read)\s*\(|\bNewsStated\s*\.\s*Read\s*\(|\bRoleAChildCannotHold\s*\(|\b(?:IdentifierItem|IdentifiersAfterName|IdentifiersBeforeName|JudgmentPartyLines|EngagedOccupation|CollectedIdentifiers|SentenceAges|StatedAgeForms|StatedAgeWording|SearchedName|NameAges|NumberChains|UnreadAges|ImplausibleAgeAtDatedDocument|ImplausibleAgeWords|SearchedNameForms|WholeMentions)\b");

    private static readonly Regex TextMember = new(@"\.\s*Text\b|\bText\s*:");

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsCore) return [];
        var rules = repo.Rules("identity-reads-no-news-text.txt");
        rules.OnlyKeys("folder", "adapter", "allow");
        var (folderRow, folder) = rules.One("folder");
        if (!repo.InProject(folder + "/") || repo.MissingFolder(folder + "/")) throw rules.Error(rules.At(folderRow), $"{folder} holds no file of Aml.Core");
        var (adapterRow, adapter) = rules.One("adapter");
        if (!repo.InProject(adapter) || repo.Missing(adapter)) throw rules.Error(rules.At(adapterRow), $"{adapter}: no such file of Aml.Core");
        var files = repo.Sources(folder + "/").Where(f => f.Path != adapter).ToList();
        return repo.Matches(files, TextRead).Concat(new AllowedLines(rules).Findings(repo, files, TextMember));
    }
}

public sealed class AllowedLines(RuleFile rules)
{
    private readonly List<(RuleRow Row, string File, string Line)> _rows =
        [.. rules.Keyed("allow").Select(k => (k.Row, Allowed: rules.Split(k, ": "))).Select(a => (a.Row, a.Allowed.Before, a.Allowed.After))];

    public IEnumerable<Finding> Findings(Repository repo, IEnumerable<(string Path, SyntaxTree Tree)> files, Regex pattern)
    {
        var found = (from file in files
                     let source = repo.Text(file.Tree)
                     from m in pattern.All(CSharpText.Mask(source))
                     let line = CSharpText.LineText(source, m.Index)
                     select (Row: Row(file.Path, line), At: Place.Of(file.Tree, m.Index), Message: $"{file.Path}: {m.Value} in {line}")).ToList();
        return found.Where(f => f.Row is null).Select(f => (f.At, f.Message))
            .Concat(_rows.Where(r => found.All(f => f.Row != r.Row)).Select(r => (rules.At(r.Row), $"allowed line no longer found: {r.Row.Text}")));
    }

    private RuleRow? Row(string path, string line) =>
        _rows.FirstOrDefault(a => path.EndsWith("/" + a.File, StringComparison.Ordinal) && line.IndexOf(a.Line, StringComparison.Ordinal) >= 0).Row;
}
