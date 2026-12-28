using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Aml.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CoreNamespaceOrderAnalyzer() : RepositoryAnalyzer("AML0003", "Namespace order")
{
    protected override IEnumerable<Finding> Findings(Repository repo) => repo.IsProduct ? new NamespaceOrder(repo).Listed(repo) : [];

    protected override NameUseRule? Uses(Repository repo) =>
        repo.IsProduct
            ? new NameUseRule(TestClasses.AllTypes(repo.Compilation.Assembly.GlobalNamespace).SelectMany(t => t.ContainingNamespace.ToDisplayString().Split('.').Prepend(t.Name)),
                new NamespaceOrder(repo).Problem)
            : null;
}

internal sealed class NamespaceOrder
{
    private readonly RuleFile _rules;
    private readonly string _project;
    private readonly ILookup<bool, RuleRow> _rows;
    private readonly string[] _names;

    public NamespaceOrder(Repository repo)
    {
        _project = repo.ProjectName;
        _rules = repo.Rules(_project.Substring(_project.IndexOf('.') + 1).ToLowerInvariant() + "-namespace-order.txt");
        _rows = _rules.Rows.ToLookup(r => r.Fields[0] == "forbid");
        _names = [.. _rows[false].Select(r => $"{_project}.{_rules.Fields(r, 1)[0]}")];
        Forbidden = [.. _rows[true].Select(r => _rules.Fields(r, 3)).Select(f => ($"{_project}.{f[1]}", $"{_project}.{f[2]}"))];
    }

    private IReadOnlyList<(string From, string Owner)> Forbidden { get; }

    public IEnumerable<Finding> Listed(Repository repo)
    {
        var declared = TestClasses.TopLevelTypes(repo.Compilation.Assembly.GlobalNamespace).ToLookup(t => t.ContainingNamespace.ToDisplayString());
        var outOfRoot = declared[_project].Select(t => (t.Locations[0], $"{t.Name} is a type of {_project} itself: place it in a namespace of {_rules.Name}"));
        var unlisted = declared.Where(d => IsOwn(d.Key) && !_names.Contains(d.Key))
            .Select(d => (d.First().Locations[0], $"{d.Key} is not in {_rules.Name}: place it in the order"));
        var undeclared = _rows[false].Where(r => !declared.Contains($"{_project}.{r.Text}"))
            .Select(r => (_rules.At(r), $"{_rules.Name} lists {r.Text}, which no type of {_project} declares"));
        var twice = _rows[false].GroupBy(r => r.Text).Where(g => g.Count() > 1)
            .Select(g => (_rules.At(g.Last()), $"{_rules.Name} lists {g.Key} {g.Count()} times"));
        var unknown = _rows[true].Where(r => r.Fields.Skip(1).Any(n => !_names.Contains($"{_project}.{n}")))
            .Select(r => (_rules.At(r), $"{_rules.Name}: a forbid row names a namespace not in the order: {r.Text}"));
        return outOfRoot.Concat(unlisted).Concat(undeclared).Concat(twice).Concat(unknown);
    }

    public string? Problem(NameUse use)
    {
        if (!IsOwn(use.Owner)) return null;
        if (use.IsGlobalUsing) return $"a global using of {use.Owner}: each file names what it uses";
        return use.From is { } from && !MayUse(from, use.Owner) ? $"{from} may not use {use.Owner}: {use.Used}" : null;
    }

    private bool MayUse(string from, string owner) =>
        !_names.Contains(from) || (Position(owner) <= Position(from) && !Forbidden.Any(f => Within(from, f.From) && Within(owner, f.Owner)));

    private int Position(string name) => _names.Contains(name) ? Array.IndexOf(_names, name) : Array.FindIndex(_names, n => Within(n, name));

    private bool IsOwn(string name) => name.StartsWith(_project + ".", StringComparison.Ordinal);

    private static bool Within(string name, string parent) => name == parent || name.StartsWith(parent + ".", StringComparison.Ordinal);
}
