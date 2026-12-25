using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>Reads one list Profile in the bank's export layout, each section by its own reader.</summary>
public sealed class ProfileExportReader : IProfileExports
{
    private const char ByteOrderMark = '\uFEFF';

    SourceProfile IProfileExports.Read(string export) => ParseProfile(export);

    string IProfileExports.ExportText(string content) => ProfileExportText(content);

    bool IProfileExports.IsUnreadable(Exception e) => IsUnreadable(e);

    /// <summary>The text a Profile file's content hash is taken on: an HTML page converted, an export as it is.</summary>
    public static string ProfileExportText(string content) =>
        content.AsSpan().TrimStart([ByteOrderMark, ' ', '\t', '\r', '\n']).StartsWith('<') ? HtmlExport.ToExportText(content, ProfileDialect) : content;

    /// <summary>A Profile export writes "label:\tvalue" and each headed table as a section.</summary>
    public static readonly HtmlExport.Dialect ProfileDialect = new(HtmlExport.PairLayout.Tab, HeadedSections: true);

    /// <summary>Whether an export reader's exception is one a layout mismatch causes (<see cref="ParseProfile"/> does not
    /// wrap them): the content is unreadable, not the reader at fault.</summary>
    public static bool IsUnreadable(Exception e) =>
        e is IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException or System.Text.Json.JsonException;

    public const int MaxNotesCharacters = ProfileNotes.MaxCharacters;

    /// <summary>One Profile file, as the export or as an HTML page: "key:\tvalue" lines, or "key:" followed by a tab-separated table.</summary>
    public static SourceProfile ParseProfile(string content)
    {
        var (scalars, tableMap, notesLines) = ProfileSections.Read(ProfileExportText(content));
        var tables = new ProfileTables(tableMap);
        var findings = tables.Findings;

        var names = ProfileNameReader.Read(tables);
        var countries = ProfileCountryReader.Rows(tables);
        var dates = ProfileDateReader.Rows(tables);
        var datesOfBirth = ProfileDateReader.DatesOfBirth(dates, findings);
        var roles = ProfileRoleReader.Roles(tables);
        var relationships = ProfileRoleReader.Relationships(tables);
        var deathDates = ProfileDateReader.DeathDates(dates, findings);
        var documents = ProfileDocumentReader.Documents(tables);
        var officialLists = ProfileListingReader.OfficialLists(tables);
        var addressRows = ProfileAddressReader.Rows(tables);
        var citizenship = ProfileCountryReader.OfKind(countries, "Citizenship", findings, strict: true);
        var addressCountries = ProfileAddressReader.Countries(addressRows, findings);
        var allegation = ProfileCountryReader.OfKind(countries, "Country of Reported Allegation", findings);
        var categories = ProfileListingReader.Categories(tables);
        var sources = ProfileListingReader.Sources(tables, scalars);
        var otherIds = ProfileDocumentReader.OtherIdentifiers(tables);
        var residence = ProfileCountryReader.OfKind(countries, "Resident of", findings);
        var deceased = ProfileDateReader.DeceasedFlag(scalars.GetValueOrDefault(ProfileSections.DeceasedKey), findings);
        var profileId = new ProfileId(scalars[ProfileSections.ProfileIdKey]);
        var notes = ProfileNotesReader.Read(notesLines, profileId, findings);
        var gender = ExportValues.ReadGender(scalars.GetValueOrDefault("性別"), findings);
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
            Documents: documents,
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
