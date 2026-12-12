namespace Aml.Infra.SharedKernel.Html;

internal sealed class ExportLines(HtmlExport.Dialect dialect)
{
    private readonly List<string> _lines = [];

    public void Add(string line) => _lines.Add(line);

    public void AddRange(IEnumerable<string> lines) => _lines.AddRange(lines);

    public void Heading(string heading)
    {
        if (!dialect.HeadedSections) _lines.Add(heading);
    }

    public void Table(List<List<string>> grid, string? heading)
    {
        var section = dialect.HeadedSections ? heading : null;
        if (section is null && grid.All(r => r.Count == 2)) LabelValueForm(grid);
        else Rows(grid, section);
    }

    public void Pair(string label, string value)
    {
        label = label.TrimEnd(':', '：', ' ');
        switch (dialect.Pair)
        {
            case HtmlExport.PairLayout.Tab: _lines.Add($"{label}:\t{value}"); break;
            case HtmlExport.PairLayout.ColonLines: ColonPair(label, value); break;
            default: _lines.Add(label); _lines.Add(value); break;
        }
    }

    public override string ToString() => string.Join('\n', _lines) + '\n';

    private void LabelValueForm(List<List<string>> grid)
    {
        foreach (var r in grid) Pair(r[0], r[1]);
    }

    private void Rows(List<List<string>> grid, string? section)
    {
        if (section is not null) _lines.Add(section.TrimEnd(':', '：') + ":");
        _lines.AddRange(grid.Select(r => string.Join('\t', r)));
    }

    private void ColonPair(string label, string value)
    {
        _lines.Add($"{label} ：");
        if (value.Length > 0) _lines.Add(value);
    }
}
