using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

/// <summary>
/// AML0022: a technology meets the core through a port, so its name appears only in its adapter and where an adapter is
/// chosen (Rules/adapter-names.txt). Read over each file's whole text, comments and literals included. A name is found
/// case-insensitively where it starts and ends an identifier part: after and before a character that is no letter or digit,
/// a change from lower case or digit to upper case, or between letters and digits; so SqliteDatabase, ONNX and Microsoft.Data.Sqlite
/// hold a name, excellent and Bonnx do not, and a name of two parts (AngleSharp) is matched across its inner boundary.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AdapterNamesAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "AML0022";
    public const string RuleFileName = "adapter-names.txt";
    private const string Composition = "composition";
    private static readonly DiagnosticDescriptor Rule = Report.Rule(Id, "A technology's name outside its adapter");
    private static readonly Regex Name = new("^[a-z0-9]+$");
    private static readonly Regex PathForm = new(@"^src/(?:(?:[^/*\s]+|\*)/)*(?:[^/*\s]+|\*)?$");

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
        if (rules.Rows.FirstOrDefault(r => r.Fields.Length < 2 || (r.Fields[0] != Composition && !Name.IsMatch(r.Fields[0]))) is { } bad)
            throw rules.Error(rules.At(bad), $"expected \"{Composition} <path>…\" or \"<name in lower case> <path>…\": {bad.Text}");
        rules.Distinct(rules.Rows, r => r.Fields[0]);
        var paths = rules.Rows.SelectMany(r => r.Fields.Skip(1).Select(path => (Row: r, Path: path))).ToList();
        if (paths.FirstOrDefault(p => !PathForm.IsMatch(p.Path)) is { Row: { } badRow } badPath)
            throw rules.Error(rules.At(badRow), $"{badPath.Path}: a path is under src/, a folder ending in /, * one whole segment: {badRow.Text}");
        var compiled = repo.Sources(repo.Project).Select(f => f.Path).ToList();
        foreach (var (row, path) in paths.Where(p => NamesNothing(repo, p.Path, compiled)))
            context.At(Rule, rules.At(row), $"{RuleFileName}: {path}: no such file or folder: update its row");
        var composition = rules.Rows.Where(r => r.Fields[0] == Composition).SelectMany(r => r.Fields.Skip(1)).Select(Pattern).ToList();
        var names = rules.Rows.Where(r => r.Fields[0] != Composition)
            .Select(r => (Name: r.Fields[0], Allowed: r.Fields.Skip(1).Select(Pattern).Concat(composition).ToList())).ToList();
        var found = repo.Sources(repo.Project).SelectMany(f =>
        {
            var text = f.Tree.GetText(context.CancellationToken).ToString();
            return names.Where(n => !n.Allowed.Any(a => a.IsMatch(f.Path))).SelectMany(n => Find(text, n.Name).Select(at => (f.Path, f.Tree, n.Name, At: at)));
        });
        foreach (var (path, tree, name, at) in found)
            context.At(Rule, Report.At(tree, at), $"{path}: {name} is named outside its adapter: {RuleFileName} lists where it may be");
    }

    public static IEnumerable<int> Find(string text, string name) =>
        Occurrences(text, name).Where(at => Boundary(text, at) && Boundary(text, at + name.Length));

    private static IEnumerable<int> Occurrences(string text, string name)
    {
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
            yield return at;
    }

    // A boundary between identifier parts at i: before i and at i stand no two characters of one part.
    private static bool Boundary(string t, int i)
    {
        if (i == 0 || i == t.Length || !char.IsLetterOrDigit(t[i - 1]) || !char.IsLetterOrDigit(t[i])) return true;
        if (char.IsDigit(t[i - 1]) != char.IsDigit(t[i])) return true;
        if (!char.IsUpper(t[i - 1]) && char.IsUpper(t[i])) return true;
        return char.IsUpper(t[i - 1]) && char.IsUpper(t[i]) && i + 1 < t.Length && char.IsLower(t[i + 1]);
    }

    private static Regex Pattern(string path) =>
        new("^" + Regex.Escape(path).Replace(@"\*", "[^/]+") + (path.EndsWith("/", StringComparison.Ordinal) ? "" : "$"));

    // Read in the project holding the path; read in Aml.Core also when no source project holds it.
    private static bool NamesNothing(Repository repo, string path, List<string> compiled)
    {
        var head = path.Split('*')[0];
        if (repo.InProject(head)) return !compiled.Any(Pattern(path).IsMatch);
        return repo.IsCore && !repo.SourceProjects().Any(p => head.StartsWith(p, StringComparison.Ordinal));
    }
}
