using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's tables by key, and the findings its readers make on them.</summary>
internal sealed class ProfileTables(Dictionary<string, List<string[]>> tables)
{
    public List<string> Findings { get; } = [];

    public IEnumerable<KeyValuePair<string, List<string[]>>> All => tables;

    public List<string[]> Table(string key) => tables.TryGetValue(key, out var rows) ? rows : [];

    public List<string[]> CompleteNumberedRows(string key, int cells, IEnumerable<string[]>? source = null)
    {
        var numbered = (source ?? Table(key)).Where(IsNumberedRow).ToList();
        if (numbered.Any(r => r.Length < cells)) Findings.Add($"{Unparseable}:{key}");
        return numbered.Where(r => r.Length >= cells).ToList();
    }
}
