using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's names: the 主要名稱 and 拼寫變化 tables, numbered rows and original-script (OSN) rows.</summary>
internal static class ProfileNameReader
{
    private const string OriginalScriptNameRow = "OSN";
    private const int NumberedNameCells = 3;
    private const int OriginalScriptNameCells = 2;

    // A name is kept as written, a label before it or a second name in its cell not split off; a cell failing
    // NameComparison.IsName is dropped with an UNPARSEABLE finding.
    internal static List<string> Read(ProfileTables tables)
    {
        var names = new List<string>();
        foreach (var key in new[] { "主要名稱", "拼寫變化" }) names.AddRange(TableNames(tables, key));
        return names;
    }

    private static List<string> TableNames(ProfileTables tables, string key)
    {
        return tables.Table(key).Where(r => IsNumberedRow(r) || r[0] == OriginalScriptNameRow)
            .Select(row => ReadName(row, key, tables.Findings))
            .OfType<string>()
            .ToList();
    }

    private static string? ReadName(string[] row, string key, List<string> findings)
    {
        var numbered = IsNumberedRow(row);
        if (row.Length < (numbered ? NumberedNameCells : OriginalScriptNameCells))
        {
            findings.Add($"{Unparseable}:{key}");
            return null;
        }
        // Surname first, as the source lists it. NA, Null or None beside another part is a name word, kept.
        string[] parts = numbered ? [row[2], row[1]] : [row[1]];
        var name = parts.All(p => SourceValues.NullIfPlaceholder(p) is null) ? ""
            : string.Join(' ', parts.Where(p => SourceValues.NullIfPlaceholder(p) is not null || SourceValues.IsPlaceholderNameWord(p)).Select(p => p.Trim()));
        if (NameComparison.IsName(name)) return name;
        findings.Add(name.Length > 0 ? $"{Unparseable}:{key}"
            : parts.All(SourceValues.IsDash) ? $"{PlaceholderDash}:{key}" : $"{PlaceholderText}:{key}");
        return null;
    }
}
