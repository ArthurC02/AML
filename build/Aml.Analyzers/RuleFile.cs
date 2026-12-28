using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Aml.Analyzers;

public sealed class RuleFile(string path, SourceText text)
{
    public string Name { get; } = Path.GetFileName(path);

    public IReadOnlyList<RuleRow> Rows { get; } =
        [.. text.Lines.Select(l => new RuleRow(l.Span, text.ToString(l.Span).Trim())).Where(r => r.Text.Length > 0)];

    public IEnumerable<(RuleRow Row, string Value)> Keyed(string key) =>
        Rows.Where(r => r.Text.StartsWith(key + " ", StringComparison.Ordinal)).Select(r => (r, r.Text.Substring(key.Length + 1).Trim()));

    public IEnumerable<string> Values(string key) => Keyed(key).Select(k => k.Value);

    public (RuleRow Row, string Value) One(string key)
    {
        var rows = Keyed(key).ToList();
        if (rows.Count == 0) throw Error(Start, $"no \"{key}\" row");
        if (rows.Count > 1) throw Error(At(rows[1].Row), $"a second \"{key}\" row");
        return rows[0];
    }

    public (string Before, string After) Split((RuleRow Row, string Value) keyed, string separator)
    {
        var at = keyed.Value.IndexOf(separator, StringComparison.Ordinal);
        if (at <= 0 || at + separator.Length >= keyed.Value.Length) throw Error(At(keyed.Row), $"expected \"…{separator}…\": {keyed.Row.Text}");
        return (keyed.Value.Substring(0, at), keyed.Value.Substring(at + separator.Length).Trim());
    }

    public string[] Fields(RuleRow row, int count) =>
        row.Fields is { } fields && fields.Length == count ? fields : throw Error(At(row), $"expected {count} fields: {row.Text}");

    public int Number(RuleRow row, string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw Error(At(row), $"expected a number, not \"{value}\"");

    public void OnlyKeys(params string[] keys) =>
        Refuse(r => !keys.Contains(r.Fields[0]) || r.Fields.Length < 2, $"a row of no known key ({string.Join(", ", keys)}) or without a value");

    public void Refuse(Func<RuleRow, bool> isBroken, string message)
    {
        if (Rows.FirstOrDefault(isBroken) is { } row) throw Error(At(row), $"{message}: {row.Text}");
    }

    public void Distinct(IEnumerable<RuleRow> rows)
    {
        if (rows.GroupBy(r => r.Fields[0], StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw Error(At(twice.ElementAt(1)), $"a second row for {twice.Key}");
    }

    public RuleDataException Error(Location location, string message) => new(location, $"{Name}: {message}");

    public Location At(RuleRow row) => Location.Create(path, row.Span, text.Lines.GetLinePositionSpan(row.Span));

    public Location Start => Location.Create(path, new TextSpan(0, 0), new LinePositionSpan(default, default));
}

public sealed class RuleRow(TextSpan span, string text)
{
    public TextSpan Span { get; } = span;
    public string Text { get; } = text;
    public string[] Fields => Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}

public sealed class RuleDataException(Location location, string message) : Exception(message)
{
    public Location Location { get; } = location;
}
