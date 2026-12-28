using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.PartiesAndLists.Txt;

public sealed class ProfileExportReader : IProfileExports
{
    private const char ByteOrderMark = '\uFEFF';

    SourceProfile IProfileExports.Read(string export) => ParseProfile(export);

    string IProfileExports.ExportText(string content) => ProfileExportText(content);

    bool IProfileExports.IsUnreadable(Exception e) => IsUnreadable(e);

    public static string ProfileExportText(string content) =>
        content.AsSpan().TrimStart([ByteOrderMark, ' ', '\t', '\r', '\n']).StartsWith('<') ? HtmlExport.ToExportText(content, ProfileDialect) : content;

    public static readonly HtmlExport.Dialect ProfileDialect = new(HtmlExport.PairLayout.Tab, HeadedSections: true);

    public static bool IsUnreadable(Exception e) =>
        e is IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException or System.Text.Json.JsonException;

    public const int MaxNotesCharacters = ProfileNotes.MaxCharacters;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S138", Justification = "The findings keep the order the tables are read in")]
    public static SourceProfile ParseProfile(string content)
    {
        var (scalars, tableMap, notesLines) = ProfileSections.Read(ProfileExportText(content));
        var tables = new ProfileTables(tableMap);
        var findings = tables.Findings;

        var names = ProfileNameReader.Read(tables);
        var countries = new ProfileCountryReader(tables);
        var dates = new ProfileDateReader(tables);
        var datesOfBirth = dates.DatesOfBirth();
        var roles = ProfileRoleReader.Roles(tables);
        var relationships = ProfileRoleReader.Relationships(tables);
        var deathDates = dates.DeathDates();
        var identifications = ProfileIdentificationReader.Identifications(tables);
        var officialLists = ProfileListingReader.OfficialLists(tables);
        var addressRows = ProfileAddressReader.Rows(tables);
        var citizenship = countries.OfKind("Citizenship", strict: true);
        var addressCountries = ProfileAddressReader.Countries(addressRows, findings);
        var allegation = countries.OfKind("Country of Reported Allegation");
        var categories = ProfileListingReader.Categories(tables);
        var sources = ProfileListingReader.Sources(tables, scalars);
        var otherIds = ProfileIdentificationReader.OtherIdentifiers(tables);
        var residence = countries.OfKind("Resident of");
        var deceased = ProfileDateReader.DeceasedFlag(scalars.GetValueOrDefault(ProfileSections.DeceasedKey), findings);
        var profileId = new ProfileId(scalars[ProfileSections.ProfileIdKey]);
        var notes = ProfileNotesReader.Read(notesLines, profileId, findings);
        var gender = new ExportField("性別", scalars.GetValueOrDefault("性別"), findings).ReadGender();
        if (scalars.TryGetValue("性別", out var genderCell)) findings.AddRange(ExportCells.MissingFieldFindings([("性別", true, genderCell)]));

        return new SourceProfile(
            ProfileKey: ProfileKey.Of(profileId),
            Gender: gender,
            Names: names.Distinct().ToList(),
            DatesOfBirth: datesOfBirth,
            Citizenship: citizenship,
            AddressCountries: addressCountries,
            Categories: categories,
            Keywords: scalars.TryGetValue("關鍵字", out var kw) ? kw.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [],
            Roles: roles,
            Relationships: relationships,
            OfficialList: officialLists.FirstOrDefault(),
            Findings: findings.Distinct().ToList(),
            Sources: sources,
            Identifications: identifications,
            AddressLines: addressRows.Select(ProfileAddressReader.Line).ToList(),
            DateOfDeath: deathDates is [var death] ? death : null,
            RecordType: scalars.GetValueOrDefault("記錄類型", "Person"),
            AllegationCountries: allegation,
            OtherIdentifiers: otherIds,
            ResidenceCountries: residence,
            Deceased: deceased,
            Notes: notes)
        {
            DeathDateCandidates = deathDates.Count > 1 ? deathDates : null,
            FurtherOfficialLists = officialLists.Count > 1 ? officialLists[1..] : null,
        };
    }
}
