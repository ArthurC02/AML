using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static partial class ProfileListingReader
{
    private const string OfficialListHeaderCell = "機關";
    private const int OfficialListRowCells = 5;
    private const int CategoryRowCells = 2;
    private const int SourceRowCells = 2;

    internal static List<OfficialListEntry> OfficialLists(ProfileTables tables)
    {
        var rows = tables.Table("名單資訊").Where(r => r[0] != OfficialListHeaderCell).ToList();
        if (rows.Any(r => r.Length < OfficialListRowCells)) tables.Findings.Add(Finding.Of(Unparseable, "名單資訊"));
        return [.. rows.Where(r => r.Length >= OfficialListRowCells)
            .Select(r => new OfficialListEntry(r[0], r[1], r[2], SourceValues.NullIfPlaceholder(r[4])))];
    }

    internal static List<SourceCategory> Categories(ProfileTables tables) =>
        tables.CompleteNumberedRows("類別", CategoryRowCells)
            .Select(r => new SourceCategory(r[1], SourceValues.NullIfPlaceholder(r.ElementAtOrDefault(2)))).ToList();

    internal static List<SourceReference> Sources(ProfileTables tables, Dictionary<string, string> scalars) =>
        tables.CompleteNumberedRows("來源", SourceRowCells)
            .Select(r => Source($"DJ:{scalars[ProfileSections.ProfileIdKey]}#source-{r[0]}", r[1], r.ElementAtOrDefault(2))).ToList();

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

    [GeneratedRegex("\\((https?://(?:[^()\\s]|\\([^()\\s]*\\))+)\\)")]
    private static partial Regex SourceUrl();
}
