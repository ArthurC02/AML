using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Aml.Analyzers;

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
