using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>What the list says of a Profile: its official list entry (名單資訊), its categories (類別) and its sources (來源).</summary>
internal static partial class ProfileListingReader
{
    private const string OfficialListHeaderCell = "機關";
    private const int OfficialListRowCells = 5;
    private const int CategoryRowCells = 2;
    private const int SourceRowCells = 2;

    internal static OfficialListEntry? OfficialList(ProfileTables tables)
    {
        var rows = tables.Table("名單資訊").Where(r => r[0] != OfficialListHeaderCell).ToList();
        if (rows.Any(r => r.Length < OfficialListRowCells)) tables.Findings.Add($"{Unparseable}:名單資訊");
        return rows.Where(r => r.Length >= OfficialListRowCells)
            .Select(r => new OfficialListEntry(r[0], r[1], r[2], SourceValues.NullIfPlaceholder(r[4]))).FirstOrDefault();
    }

    internal static List<SourceCategory> Categories(ProfileTables tables) =>
        tables.CompleteNumberedRows("類別", CategoryRowCells)
            .Select(r => new SourceCategory(r[1], SourceValues.NullIfPlaceholder(r.ElementAtOrDefault(2)))).ToList();

    internal static List<SourceReference> Sources(ProfileTables tables, Dictionary<string, string> scalars) =>
        tables.CompleteNumberedRows("來源", SourceRowCells)
            .Select(r => Source($"DJ:{scalars[ProfileSections.ProfileIdKey]}#source-{r[0]}", r[1], r.ElementAtOrDefault(2))).ToList();

    // "Liberty Times (Chinese - Traditional), 06-Sep-2026, on Factiva.com (https://…)" + "2026/9/10 下午 01:00:15"
    private static SourceReference Source(string id, string text, string? retrieved)
    {
        var parts = text.Split(", ");
        var published = parts.Skip(1)
            .Select(p => DateTime.TryParseExact(p.Trim(), "dd-MMM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null)
            .FirstOrDefault(d => d is not null);
        var url = SourceUrl().Match(text) is { Success: true } m ? m.Groups[1].Value : null;
        var retrievedOn = SourceValues.NullIfPlaceholder(retrieved)?.Split(' ')[0] is { } r && PartialDate.Parse(r) is { } rd ? rd.ToString() : null;
        return new SourceReference(id, parts[0].Trim(), url, published, retrievedOn);
    }

    // No '(' inside the URL: a run of "(http://a" does not rescan to the end from every '(' (quadratic in the cell).
    [GeneratedRegex("\\((https?://[^()\\s]+)\\)")]
    private static partial Regex SourceUrl();
}
