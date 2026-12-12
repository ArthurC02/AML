using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.SharedKernel.Html;

namespace Aml.Infra.PartiesAndLists.Txt;

/// <summary>Reads one list Profile in the bank's export layout, and its attached news; the cell readers here read every
/// file of that layout.</summary>
public static partial class ProfileExportReader
{
    private const char ByteOrderMark = '\uFEFF';

    internal const string Unparseable = Findings.Unparseable;
    internal const string Ambiguous = Findings.Ambiguous;
    private const string FieldAbsent = "FIELD_ABSENT";
    private const string FieldBlank = "FIELD_BLANK";
    public const string PlaceholderDash = "PLACEHOLDER_DASH";
    private const string PlaceholderText = "PLACEHOLDER_TEXT";
    internal const string RegistrationNumberType = "REGISTRATION_NUMBER";

    internal static IEnumerable<string> MissingFieldFindings(IEnumerable<(string Field, bool Present, string? Raw)> fields) =>
        fields.Where(f => !f.Present || SourceValues.NullIfPlaceholder(f.Raw) is null).Select(f =>
            !f.Present ? $"{FieldAbsent}:{f.Field}"
            : string.IsNullOrWhiteSpace(f.Raw) ? $"{FieldBlank}:{f.Field}"
            : SourceValues.IsDash(f.Raw!) ? $"{PlaceholderDash}:{f.Field}"
            : $"{PlaceholderText}:{f.Field}");

    internal static string[] Cells(string line) => line.Split('\t').Select(c => c.Trim()).ToArray();

    internal static bool IsNumberedRow(string[] cells) => int.TryParse(CjkText.HalfWidth(cells[0]), out _);

    internal static string? Country(string field, string? raw, List<string> findings)
    {
        var (codes, ambiguous) = ReadCountryCell(field, raw, findings, single: true);
        return !ambiguous && codes is [var code] ? code : null;
    }

    internal static IReadOnlyList<string> ReadCountries(string field, string? raw, List<string> findings, bool strict = false) =>
        ReadCountryCell(field, raw, findings, strict: strict).Codes;

    // A raw cell: bare NA is a placeholder here, not Namibia (only a typed record reads it as a code). Strict for a
    // country a deciding rule rests on (an identifier's jurisdiction, a nationality, a citizenship).
    internal static (IReadOnlyList<string> Codes, bool Ambiguous) ReadCountryCell(string field, string? raw, List<string> findings, bool single = false, bool strict = false)
    {
        var (codes, ambiguous) = SourceValues.CountryValues(raw, strict);
        ambiguous |= single && codes.Count > 1;
        if (ambiguous) findings.Add($"{Ambiguous}:{field}");
        else if (codes.Count == 0 && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{PlaceholderText}:{field}");
        return (codes, ambiguous);
    }

    internal static Gender? ReadGender(string? raw, List<string> findings)
    {
        var value = SourceValues.Gender(raw);
        if (value is null && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{Unparseable}:\u6027\u5225");
        return value;
    }

    // A registration number keeps the label it came with (TypeAsWritten): only a uniform-number label lets it conclude.
    internal static Document? ReadDocument(string? type, string? rawNumber, string? country, bool ambiguous, List<string> findings, string? written)
    {
        if (SourceValues.NullIfPlaceholder(rawNumber) is not { } number) return null;
        if (DocumentNumbers.ComparableKey(number, type) is null) findings.Add($"{Unparseable}:\u8B49\u4EF6\u865F\u78BC");
        return new Document(type, number, country) { IssuingCountryAmbiguous = ambiguous, TypeAsWritten = type == RegistrationNumberType ? written : null };
    }

    private static string? BankDocumentTypeOfProfileId(string type, string? country) => (SourceValues.NullIfPlaceholder(type)?.ToUpperInvariant(), country) switch
    {
        ("NATIONAL ID" or "NATIONAL IDENTIFICATION NUMBER", "TW") => "TW_NATIONAL_ID",
        ("RESIDENT CERTIFICATE", "TW") => "TW_RESIDENT_CERTIFICATE",
        ("PASSPORT" or "PASSPORT NO.", _) => "PASSPORT",
        var (t, _) when DocumentNumbers.IsRegistrationLabel(t) => RegistrationNumberType,
        ("IMO" or "IMO NUMBER" or "IMO NO.", _) => "IMO_NUMBER",
        var (other, _) => other,
    };

    /// <summary>The text a Profile file's content hash is taken on: an HTML page converted, an export as it is.</summary>
    public static string ProfileExportText(string content) =>
        content.AsSpan().TrimStart([ByteOrderMark, ' ', '\t', '\r', '\n']).StartsWith('<') ? HtmlExport.ToExportText(content, ProfileDialect) : content;

    /// <summary>A Profile export writes "label:\tvalue" and each headed table as a section.</summary>
    public static readonly HtmlExport.Dialect ProfileDialect = new(HtmlExport.PairLayout.Tab, HeadedSections: true);

    /// <summary>Whether an export reader's exception is one a layout mismatch causes (<see cref="ParseProfile"/> does not
    /// wrap them): the content is unreadable, not the reader at fault.</summary>
    public static bool IsUnreadable(Exception e) =>
        e is IndexOutOfRangeException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or IOException or System.Text.Json.JsonException;

    private const string ProfileIdKey = "Profile_ID";
    private const string OriginalScriptNameRow = "OSN";
    private const string OfficialListHeaderCell = "機關";
    private const int NumberedNameCells = 3;
    private const int OriginalScriptNameCells = 2;
    private const int CountryRowCells = 3;
    private const int DateRowCells = 2;
    private const int RoleRowCells = 3;
    private const int RelationshipRowCells = 5;
    private const int DocumentRowCells = 4;
    private const int OfficialListRowCells = 5;
    private const int AddressRowCells = 3;
    private const int CategoryRowCells = 2;
    private const int SourceRowCells = 2;
    private const int OtherIdentifierRowCells = 3;

    private sealed class ProfileTables(Dictionary<string, List<string[]>> tables)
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

    /// <summary>One Profile file, as the export or as an HTML page: "key:\tvalue" lines, or "key:" followed by a tab-separated table.</summary>
    public static SourceProfile ParseProfile(string content)
    {
        var (scalars, tableMap, notesLines) = ReadProfileSections(ProfileExportText(content));
        var tables = new ProfileTables(tableMap);
        var findings = tables.Findings;

        var names = ReadNames(tables);
        var countries = tables.CompleteNumberedRows("國家資料", CountryRowCells);
        var dates = tables.CompleteNumberedRows("日期", DateRowCells);
        var datesOfBirth = ReadDatesOfBirth(dates, findings);
        var roles = ReadRoles(tables);
        var relationships = ReadRelationships(tables);
        var deathDates = ReadDeathDates(dates, findings);
        var documents = ReadDocuments(tables);
        var official = ReadOfficialList(tables);
        var addressRows = tables.CompleteNumberedRows("地址", AddressRowCells);
        var citizenship = CountriesOfKind(countries, "Citizenship", findings, strict: true);
        var addressCountries = MappedAddressCountries(addressRows, findings);
        var allegation = CountriesOfKind(countries, "Country of Reported Allegation", findings);
        var categories = tables.CompleteNumberedRows("類別", CategoryRowCells)
            .Select(r => new SourceCategory(r[1], SourceValues.NullIfPlaceholder(r.ElementAtOrDefault(2)))).ToList();
        var sources = tables.CompleteNumberedRows("來源", SourceRowCells)
            .Select(r => Source($"DJ:{scalars[ProfileIdKey]}#source-{r[0]}", r[1], r.ElementAtOrDefault(2))).ToList();
        var otherIds = ReadOtherIdentifiers(tables);
        var residence = CountriesOfKind(countries, "Resident of", findings);
        var deceased = DeceasedFlag(scalars.GetValueOrDefault(DeceasedKey), findings);
        var notes = ReadNotes(notesLines, scalars[ProfileIdKey], findings);
        var gender = ReadGender(scalars.GetValueOrDefault("性別"), findings);
        if (scalars.TryGetValue("性別", out var genderCell)) findings.AddRange(MissingFieldFindings([("性別", true, genderCell)]));

        return new SourceProfile(
            ProfileKey: ProfileKey.Of(scalars[ProfileIdKey]),
            Gender: gender,
            Names: names.Distinct().ToList(),
            DatesOfBirth: datesOfBirth,
            Citizenship: citizenship,
            AddressCountries: addressCountries,
            Categories: categories,
            Keywords: scalars.TryGetValue("關鍵字", out var kw) ? kw.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [],
            Roles: roles,
            Relationships: relationships,
            OfficialList: official,
            Findings: findings.Distinct().ToList(),
            Sources: sources,
            Documents: documents,
            AddressLines: addressRows.Select(AddressLine).ToList(),
            DateOfDeath: deathDates is [var death] ? death : null,
            RecordType: scalars.GetValueOrDefault("記錄類型", "Person"),
            AllegationCountries: allegation,
            OtherIdentifiers: otherIds,
            ResidenceCountries: residence,
            Deceased: deceased,
            Notes: notes)
        {
            DeathDateCandidates = deathDates.Count > 1 ? deathDates : null,
        };
    }

    private const string DeceasedKey = "已故?";

    // An unreadable flag is AMBIGUOUS, not UNPARSEABLE: the flag decides nothing, so it must not downgrade a hard conflict
    // as an unparsed Profile value does (HardConflictGate.SourceQualityConcern).
    private static bool? DeceasedFlag(string? raw, List<string> findings)
    {
        var flag = SourceValues.Flag(raw);
        if (flag == FlagValue.Unparseable) findings.Add($"{Ambiguous}:{DeceasedKey}");
        return flag switch { FlagValue.Yes => true, FlagValue.No => false, _ => null };
    }

    private sealed record NotesLines(int FirstLine, List<string> Lines);

    private static (Dictionary<string, string> Scalars, Dictionary<string, List<string[]>> Tables, NotesLines? Notes) ReadProfileSections(string content)
    {
        var sections = new ProfileSections();
        var all = content.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < all.Length; i++) sections.Read(all, i);
        return (sections.Scalars, sections.Tables, sections.Notes);
    }

    // Where the reading stands: in a key's table (section), in the notes, or between them.
    private sealed class ProfileSections
    {
        private string? _section;
        private bool _inNotes;

        public Dictionary<string, string> Scalars { get; } = [];
        public Dictionary<string, List<string[]>> Tables { get; } = [];
        public NotesLines? Notes { get; private set; }

        public void Read(string[] all, int i)
        {
            var line = all[i];
            // A second notes heading continues the same notes: nothing written under either is dropped.
            if (NotesStart().Match(line) is { Success: true } start)
            {
                (Notes ??= new NotesLines(i + 1, [])).Lines.Add(start.Groups[1].Value.Trim());
                (_inNotes, _section) = (true, null);
                return;
            }
            var m = KeyLine().Match(line);
            if (_inNotes && !(m.Success && EndsNotes(m, all.ElementAtOrDefault(i + 1))))
            {
                Notes!.Lines.Add(line.Trim());
                return;
            }
            _inNotes = false;
            if (m.Success) _section = ReadKey(m, Scalars, Tables);
            else if (_section is not null && line.Contains('\t', StringComparison.Ordinal)) Tables[_section].Add(Cells(line));
        }
    }

    // One Profile a file: a second, different Profile_ID would mix another record's tables into this one.
    private static string? ReadKey(Match m, Dictionary<string, string> scalars, Dictionary<string, List<string[]>> tables)
    {
        var key = m.Groups[1].Value.Trim();
        var value = m.Groups[2].Value.Trim();
        if (key == ProfileIdKey && scalars.TryGetValue(key, out var first) && CjkText.HalfWidth(first) != CjkText.HalfWidth(value))
            throw new FormatException("A Profile file declares two Profile_IDs.");
        if (value.Length > 0)
        {
            scalars[key] = value;
            return null;
        }
        tables[key] = [];
        return key;
    }

    [GeneratedRegex("^\\s*(?:Watchlist\\s+)?ProfileNotes\\s*[:：](.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NotesStart();

    private static readonly HashSet<string> KnownProfileKeys =
        [ProfileIdKey, "記錄類型", "性別", DeceasedKey, "狀態", "關鍵字", "主要名稱", "拼寫變化", "國家資料", "日期", "職位", "地址", "身分證明", "其他識別碼", "名單資訊", "類別", "來源"];

    // Any other key line (備註：…, https:, Charges:) is notes text: an unknown scalar key after the notes is kept in them.
    private static bool EndsNotes(Match key, string? next) =>
        KnownProfileKeys.Contains(key.Groups[1].Value.Trim())
        || (key.Groups[2].Value.Trim().Length == 0 && next?.Contains('\t', StringComparison.Ordinal) == true);

    [GeneratedRegex("(?<![^\\s])(Last Reviewed Date|Record Status|Comments|Keywords|People mentioned|Companies mentioned|Associated Entity Details|Profile)\\s*[:：]")]
    private static partial Regex NoteLabel();

    public const int MaxNotesCharacters = ProfileNotes.MaxCharacters;

    // Compacted before the cap, so blank lines, indentation and padding cost nothing against it.
    private static ProfileNotes? ReadNotes(NotesLines? lines, string profileId, List<string> findings)
    {
        var raw = TextSpacing.CompactNotes(string.Join('\n', lines?.Lines ?? []));
        if (lines is null || raw.Length == 0) return null;
        if (raw.Length > MaxNotesCharacters)
        {
            raw = TextCharacters.Head(raw, MaxNotesCharacters);
            findings.Add(Findings.NotesTruncated);
        }
        // Wrapped lines are one text: the parts are read on the lines joined with a space.
        var flat = raw.Replace('\n', ' ');
        var labels = NoteLabel().Matches(flat);
        var parts = new List<ProfileNotePart>();
        var before = flat[..(labels.Count > 0 ? labels[0].Index : flat.Length)].Trim();
        if (before.Length > 0) parts.Add(new(null, before));
        for (var i = 0; i < labels.Count; i++)
        {
            var from = labels[i].Index + labels[i].Length;
            var to = i + 1 < labels.Count ? labels[i + 1].Index : flat.Length;
            parts.Add(new(labels[i].Groups[1].Value, flat[from..to].Trim()));
        }
        return new ProfileNotes(raw, $"名單資料_{profileId}.txt:{lines.FirstLine}", parts);
    }

    // A name is kept as written, a label before it or a second name in its cell not split off; a cell failing
    // NameComparison.IsName is dropped with an UNPARSEABLE finding.
    private static List<string> ReadNames(ProfileTables tables)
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

    private static List<PartialDate> ReadDatesOfBirth(List<string[]> dates, List<string> findings)
    {
        // A cell may hold several dates ("1980/05/20 / 1950/01/01"): each is a birth date of its own.
        var cells = dates.Where(r => r[1] == "Date of Birth").Select(r => PartialDate.ParseAll(r.ElementAtOrDefault(2))).ToList();
        var parsed = cells.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).ToList();
        if (parsed.Count > 1) findings.Add(Findings.ProfileMultipleDob);
        if (cells.Any(d => d is null)) findings.Add($"{Unparseable}:Date of Birth");
        return parsed;
    }

    private static List<PartialDate> ReadDeathDates(List<string[]> dates, List<string> findings)
    {
        var cells = dates.Where(r => r[1] == Findings.DateOfDeathField).Select(r => PartialDate.ParseAll(r.ElementAtOrDefault(2))).ToList();
        if (cells.Any(d => d is null)) findings.Add($"{Unparseable}:{Findings.DateOfDeathField}");
        var deaths = cells.OfType<IReadOnlyList<PartialDate>>().SelectMany(d => d).Distinct().ToList();
        if (deaths.Count > 1) findings.Add($"{Ambiguous}:{Findings.DateOfDeathField}");
        return deaths;
    }

    // A placeholder organisation (-, N/A) is a role without its organisation: kept empty (SourceValues.IsOrganization).
    private static List<ProfileRole> ReadRoles(ProfileTables tables) =>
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

    private static List<ProfileRelationship> ReadRelationships(ProfileTables tables) =>
        tables.All.Where(t => t.Value.FirstOrDefault()?.Contains(ProfileIdKey) == true)
            .SelectMany(t => tables.CompleteNumberedRows(t.Key, RelationshipRowCells, t.Value))
            .Select(r => new ProfileRelationship(r[1], r[2], r[4], r[3] == "Entity")).ToList();

    // ponytail: the ID table layout (編號 類型 號碼 國家) is assumed until an export shows one; no sample has it yet.
    private static List<Document> ReadDocuments(ProfileTables tables) =>
        tables.CompleteNumberedRows("身分證明", DocumentRowCells)
            .Select(r =>
            {
                var (countries, ambiguous) = ReadCountryCell("發照地", r[3], tables.Findings, single: true, strict: true);
                var country = !ambiguous && countries is [var code] ? code : null;
                tables.Findings.AddRange(MissingFieldFindings([("證件號碼", true, r[2]), ("證件種類", true, r[1]), ("發照地", true, r[3])]));
                return ReadDocument(BankDocumentTypeOfProfileId(r[1], country), r[2], country, ambiguous, tables.Findings, SourceValues.NullIfPlaceholder(r[1]));
            })
            .OfType<Document>().ToList();

    private static OfficialListEntry? ReadOfficialList(ProfileTables tables)
    {
        var rows = tables.Table("名單資訊").Where(r => r[0] != OfficialListHeaderCell).ToList();
        if (rows.Any(r => r.Length < OfficialListRowCells)) tables.Findings.Add($"{Unparseable}:名單資訊");
        return rows.Where(r => r.Length >= OfficialListRowCells)
            .Select(r => new OfficialListEntry(r[0], r[1], r[2], SourceValues.NullIfPlaceholder(r[4]))).FirstOrDefault();
    }

    // ponytail: the 其他識別碼 table layout (編號 類型 號碼) is assumed; no sample has one yet.
    private static List<OtherIdentifier> ReadOtherIdentifiers(ProfileTables tables) =>
        tables.CompleteNumberedRows("其他識別碼", OtherIdentifierRowCells).Select(r => new OtherIdentifier(r[1], r[2])).ToList();

    // Citizenship is read strictly: the name and birth match and the nationality evidence rest on it.
    private static List<string> CountriesOfKind(List<string[]> countries, string kind, List<string> findings, bool strict = false) =>
        countries.Where(r => r[1] == kind).SelectMany(r =>
        {
            findings.AddRange(MissingFieldFindings([(kind, true, r[2])]));
            return ReadCountries(kind, r[2], findings, strict);
        }).Distinct().ToList();

    private static List<string> MappedAddressCountries(List<string[]> addressRows, List<string> findings) =>
        addressRows.Select(r => Country("地址", r[^1], findings)).OfType<string>().ToList();

    private static string AddressLine(string[] row) => string.Join(", ", row[1..^1].Where(x => SourceValues.NullIfPlaceholder(x) is not null));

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

    // "Profile_ID: 1", "性別:\tMale", "類別:"; excludes free text such as "Watchlist ProfileNotes: ..." (key has a space).
    [GeneratedRegex("^([^\\s:：]+\\??)[:：]\\s*(.*)$")]
    private static partial Regex KeyLine();
}
