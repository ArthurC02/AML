using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.PartiesAndLists.Txt;

internal static class ProfileRoleReader
{
    private const int RoleRowCells = 3;
    private const int RelationshipRowCells = 5;

    internal static List<ProfileRole> Roles(ProfileTables tables) =>
        tables.CompleteNumberedRows("職位", RoleRowCells).Select(r =>
        {
            tables.Findings.AddRange(MissingFieldFindings([("職位.機構", true, r[2])]));
            return new ProfileRole(r[1], SourceValues.NullIfPlaceholder(r[2]) ?? "",
                RoleDate(r.ElementAtOrDefault(3), tables.Findings), RoleDate(r.ElementAtOrDefault(4), tables.Findings));
        }).ToList();

    private static PartialDate? RoleDate(string? raw, List<Finding> findings)
    {
        var date = PartialDate.Parse(raw);
        if (date is null && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add(Finding.Of(Unparseable, "職位"));
        return date;
    }

    internal static List<ProfileRelationship> Relationships(ProfileTables tables) =>
        tables.All.Where(t => t.Value.FirstOrDefault()?.Contains(ProfileSections.ProfileIdKey) == true)
            .SelectMany(t => tables.CompleteNumberedRows(t.Key, RelationshipRowCells, t.Value))
            .Select(r => new ProfileRelationship(new(r[1]), r[2], r[4], r[3] == "Entity")).ToList();
}
