using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>A Profile's ties: the positions of its 職位 table and the related Profiles of each table headed by a Profile_ID.</summary>
internal static class ProfileRoleReader
{
    private const int RoleRowCells = 3;
    private const int RelationshipRowCells = 5;

    // A placeholder organisation (-, N/A) is a role without its organisation: kept empty (SourceValues.IsOrganization).
    internal static List<ProfileRole> Roles(ProfileTables tables) =>
        tables.CompleteNumberedRows("職位", RoleRowCells).Select(r =>
        {
            tables.Findings.AddRange(MissingFieldFindings([("職位.機構", true, r[2])]));
            return new ProfileRole(r[1], SourceValues.NullIfPlaceholder(r[2]) ?? "",
                RoleDate(r.ElementAtOrDefault(3), tables.Findings), RoleDate(r.ElementAtOrDefault(4), tables.Findings));
        }).ToList();

    private static PartialDate? RoleDate(string? raw, List<string> findings)
    {
        var date = PartialDate.Parse(raw);
        if (date is null && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{Unparseable}:職位");
        return date;
    }

    internal static List<ProfileRelationship> Relationships(ProfileTables tables) =>
        tables.All.Where(t => t.Value.FirstOrDefault()?.Contains(ProfileSections.ProfileIdKey) == true)
            .SelectMany(t => tables.CompleteNumberedRows(t.Key, RelationshipRowCells, t.Value))
            .Select(r => new ProfileRelationship(new(r[1]), r[2], r[4], r[3] == "Entity")).ToList();
}
