using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AdapterNamesAnalyzer() : RepositoryAnalyzer("AML0022", "A technology's name outside its adapter")
{
    private const string RuleFileName = "adapter-names.txt";
    private const string Composition = "composition";
    private static readonly Regex Name = new("^[a-z0-9]+$");
    private static readonly Regex PathForm = new(@"^src/(?:(?:[^/*\s]+|\*)/)*(?:[^/*\s]+|\*)?$");

    protected override IEnumerable<Finding> Findings(Repository repo)
    {
        if (!repo.IsProduct) return [];
        var rules = repo.Rules(RuleFileName);
        rules.Refuse(r => r.Fields.Length < 2 || (r.Fields[0] != Composition && !Name.IsMatch(r.Fields[0])),
            $"expected \"{Composition} <path>…\" or \"<name in lower case> <path>…\"");
        rules.Distinct(rules.Rows);
        var paths = rules.Rows.SelectMany(r => r.Fields.Skip(1), (r, path) => (Row: r, Path: path)).ToList();
        if (paths.FirstOrDefault(p => !PathForm.IsMatch(p.Path)) is { Row: { } bad, Path: { } badPath })
            throw rules.Error(rules.At(bad), $"{badPath}: a path is under src/, a folder ending in /, * one whole segment: {bad.Text}");
        return paths.Where(p => NamesNothing(repo, p.Path)).Select(p => (rules.At(p.Row), $"{RuleFileName}: {p.Path}: no such file or folder: update its row"))
            .Concat(Outside(repo, rules.Rows.ToLookup(r => r.Fields[0], r => r.Fields.Skip(1).Select(Pattern))));
    }

    private static IEnumerable<Finding> Outside(Repository repo, ILookup<string, IEnumerable<Regex>> allowed)
    {
        var composition = allowed[Composition].SelectMany(p => p).ToList();
        return from file in repo.Sources()
               where !composition.Any(p => p.IsMatch(file.Path))
               let text = repo.Text(file.Tree)
               from name in allowed
               where name.Key != Composition && !name.SelectMany(p => p).Any(p => p.IsMatch(file.Path))
               from at in Find(text, name.Key)
               select (Place.Of(file.Tree, at), $"{file.Path}: {name.Key} is named outside its adapter: {RuleFileName} lists where it may be");
    }

    public static IEnumerable<int> Find(string text, string name) =>
        Occurrences(text, name).Where(at => Boundary(text, at) && Boundary(text, at + name.Length));

    private static IEnumerable<int> Occurrences(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
            yield return at;
    }

    private static bool Boundary(string t, int i)
    {
        if (i == 0 || i == t.Length || !char.IsLetterOrDigit(t[i - 1]) || !char.IsLetterOrDigit(t[i])) return true;
        if (char.IsDigit(t[i - 1]) != char.IsDigit(t[i])) return true;
        if (!char.IsUpper(t[i - 1]) && char.IsUpper(t[i])) return true;
        return char.IsUpper(t[i - 1]) && char.IsUpper(t[i]) && i + 1 < t.Length && char.IsLower(t[i + 1]);
    }

    private static Regex Pattern(string path) =>
        new("^" + Regex.Escape(path).Replace(@"\*", "[^/]+") + (path.EndsWith("/", StringComparison.Ordinal) ? "" : "$"));

    private static bool NamesNothing(Repository repo, string path)
    {
        var head = path.Split('*')[0];
        return repo.InProject(head) ? !repo.Sources(head).Any(s => Pattern(path).IsMatch(s.Path)) : repo.IsCore && repo.InNoProject(head);
    }
}
