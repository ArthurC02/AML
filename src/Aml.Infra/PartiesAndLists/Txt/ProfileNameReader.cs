using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileNameReader
{
    private const string OriginalScriptNameRow = "OSN";
    private const int NumberedNameCells = 3;
    private const int OriginalScriptNameCells = 2;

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

    private static string? ReadName(string[] row, string key, List<Finding> findings)
    {
        var numbered = IsNumberedRow(row);
        if (row.Length < (numbered ? NumberedNameCells : OriginalScriptNameCells))
        {
            findings.Add(Finding.Of(Unparseable, key));
            return null;
        }
        string[] parts = numbered ? [row[2], row[1]] : [row[1]];
        var name = parts.All(p => SourceValues.NullIfPlaceholder(p) is null) ? ""
            : string.Join(' ', parts.Where(p => SourceValues.NullIfPlaceholder(p) is not null || SourceValues.IsPlaceholderNameWord(p)).Select(p => p.Trim()));
        if (NameComparison.IsName(name)) return name;
        findings.Add(Finding.Of(WhyNoName(name, parts), key));
        return null;
    }

    private static string WhyNoName(string name, string[] parts)
    {
        if (name.Length > 0) return Unparseable;
        return parts.All(SourceValues.IsDash) ? PlaceholderDash : PlaceholderText;
    }
}
