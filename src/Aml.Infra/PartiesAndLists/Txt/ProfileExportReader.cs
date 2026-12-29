using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.PartiesAndLists.Txt;

public sealed class ProfileExportReader : IProfileExports
{
    private const int AddressRowCells = 3;
    private const char ByteOrderMark = '\uFEFF';

    SourceProfile IProfileExports.Read(string export) => ParseProfile(export);

    string IProfileExports.ExportText(string content) => ProfileExportText(content);

    ProfileKey? IProfileExports.KeyIfReadable(string export)
    {
        try
        {
            return ParseProfile(export).ProfileKey;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return null;
        }
    }

    public static string ProfileExportText(string content) =>
        content.AsSpan().TrimStart([ByteOrderMark, ' ', '\t', '\r', '\n']).StartsWith('<') ? HtmlExport.ToExportText(content, ProfileDialect) : content;

    public static readonly HtmlExport.Dialect ProfileDialect = new(HtmlExport.PairLayout.Tab, HeadedSections: true);

    public static bool IsUnreadable(Exception e) =>
        e is IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException or System.Text.Json.JsonException;

    public static SourceProfile ParseProfile(string content)
    {
        var (scalars, tableMap, notesLines) = ProfileSections.Read(ProfileExportText(content));
        var tables = new ProfileTables(tableMap);
        var profileId = new ProfileId(scalars[ProfileSections.ProfileIdKey]);
        var names = ProfileNameReader.Read(tables).Distinct().ToList();
        var countries = new ProfileCountryReader(tables);
        var named = new SourceProfile(ProfileKey.Of(profileId), Gender: null, names, [], [], [], [], [], [], [], null, [], []);
        var placed = WithPlaces(WithOfficialLists(WithDatesRolesAndDocuments(named, tables), tables), tables, countries);
        var listed = placed with
        {
            Categories = ProfileListingReader.Categories(tables),
            Sources = ProfileListingReader.Sources(tables, scalars),
            OtherIdentifiers = ProfileIdentificationReader.OtherIdentifiers(tables),
            ResidenceCountries = countries.OfKind("Resident of"),
            Deceased = ProfileDateReader.DeceasedFlag(scalars.GetValueOrDefault(ProfileSections.DeceasedKey), tables.Findings),
            Notes = ProfileNotesReader.Read(notesLines, profileId, tables.Findings),
        };
        return WithSingleFields(listed, scalars, tables.Findings) with { Findings = tables.Findings.Distinct().ToList() };
    }

    private static SourceProfile WithDatesRolesAndDocuments(SourceProfile profile, ProfileTables tables)
    {
        var dates = new ProfileDateReader(tables);
        var read = profile with
        {
            DatesOfBirth = dates.DatesOfBirth(),
            Roles = ProfileRoleReader.Roles(tables),
            Relationships = ProfileRoleReader.Relationships(tables),
        };
        var deathDates = dates.DeathDates();
        return read with
        {
            DateOfDeath = deathDates is [var death] ? death : null,
            DeathDateCandidates = deathDates.Count > 1 ? deathDates : null,
            Identifications = ProfileIdentificationReader.Identifications(tables),
        };
    }

    private static SourceProfile WithOfficialLists(SourceProfile profile, ProfileTables tables)
    {
        var entries = ProfileListingReader.OfficialLists(tables);
        return profile with { OfficialList = entries.FirstOrDefault(), FurtherOfficialLists = entries.Count > 1 ? entries[1..] : null };
    }

    private static SourceProfile WithPlaces(SourceProfile profile, ProfileTables tables, ProfileCountryReader countries)
    {
        var addresses = tables.CompleteNumberedRows("地址", AddressRowCells);
        return profile with
        {
            AddressLines = addresses.Select(r => string.Join(", ", r[1..^1].Where(x => SourceValues.NullIfPlaceholder(x) is not null))).ToList(),
            Citizenship = countries.OfKind(FieldLabels.Citizenship, strict: true),
            AddressCountries = addresses.Select(r => new ExportField("地址", r[^1], tables.Findings).ReadCountry()?.Alpha2).OfType<string>().ToList(),
            AllegationCountries = countries.OfKind("Country of Reported Allegation"),
        };
    }

    private static SourceProfile WithSingleFields(SourceProfile profile, Dictionary<string, string> scalars, List<Finding> findings)
    {
        var gender = new ExportField(FieldLabels.Gender, scalars.GetValueOrDefault(FieldLabels.Gender), findings).ReadGender();
        if (scalars.TryGetValue(FieldLabels.Gender, out var genderCell)) findings.AddRange(ExportCells.MissingFieldFindings([(FieldLabels.Gender, true, genderCell)]));
        return profile with
        {
            Gender = gender,
            RecordType = scalars.GetValueOrDefault("記錄類型", "Person"),
            RecordStatus = SourceValues.NullIfPlaceholder(scalars.GetValueOrDefault("狀態")),
            Keywords = scalars.GetValueOrDefault("關鍵字", "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        };
    }
}
