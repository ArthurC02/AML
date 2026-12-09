using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.Cases;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Infra.Txt;

/// <summary>Reads one case folder in the bank's .txt export layout (samples/golden/README.md); HTML pages arrive converted by HtmlExport.</summary>
public static partial class TxtCaseReader
{
    private const string CaseInfoPrefix = "案件資訊";
    private const string CaseInfoFile = "案件資訊.txt";
    private const string CustomerFile = "客戶-背景資料.txt";
    private const string RelatedPartyFile = "客戶-關聯人背景資料.txt";
    private const string ContactFile = "客戶-聯絡資料.txt";
    private const string CustomerCategory = "客戶";

    public static CaseInput ReadFiles(IReadOnlyDictionary<string, string> files) =>
        ReadFiles(files.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value)));

    /// <summary>
    /// The export files, and the received and found pages (<see cref="PageSnapshots"/>), the URLs (<see cref="RequestedPages"/>) and
    /// list search (<see cref="ListSearch"/>) a Case was given, never a client's upload.
    /// </summary>
    public static CaseInput ReadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        // A page held both as received and as found is one received page (SOURCE_PAGE): its found file is not read.
        var received = files.Keys.Where(k => PageSnapshots.IsFile(k) && !PageSnapshots.IsFound(k)).Select(ProfileFileNames.LastSegment).ToHashSet(StringComparer.Ordinal);
        var pages = files.Where(f => PageSnapshots.IsFile(f.Key) && !(PageSnapshots.IsFound(f.Key) && received.Contains(PageSnapshots.ReceivedFileName(f.Key))))
            .OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        var search = files.Where(f => ListSearch.IsFile(f.Key)).ToList();
        var retrieved = search.Count == 0 ? null : ReadOrMalformed(ListSearch.FileName, () => ListSearch.Read(Encoding.UTF8.GetString(search[0].Value)));
        var urls = files.Where(f => RequestedPages.IsFile(f.Key)).ToList();
        var requested = urls.Count == 0 ? null : ReadOrMalformed(RequestedPages.FileName, () => RequestedPages.Read(Encoding.UTF8.GetString(urls[0].Value)));
        var input = ReadExport(CaseExport.Of(files.Where(f => !PageSnapshots.IsFile(f.Key) && !ListSearch.IsFile(f.Key) && !RequestedPages.IsFile(f.Key))
            .Select(f => (ProfileFileNames.LastSegment(f.Key), f.Value))), retrieved?.Candidates.Select(c => c.ProfileId) ?? []);
        if (pages.Count == 0 && search.Count == 0 && urls.Count == 0) return input;
        var hashes = new Dictionary<string, string>(input.SourceHashes!);
        foreach (var (name, bytes) in pages.Concat(search).Concat(urls)) hashes[ProfileFileNames.LastSegment(name)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var read = pages.Select(p => (Found: PageSnapshots.IsFound(p.Key), Page: ReadOrMalformed(ProfileFileNames.LastSegment(p.Key), () => PageSnapshots.Read(Encoding.UTF8.GetString(p.Value))))).ToList();
        return input with
        {
            SourceHashes = hashes,
            Pages = read.Count == 0 ? null : [.. read.Select(r => r.Page)],
            Retrieved = retrieved,
            FoundPageIds = read.Any(r => r.Found) ? [.. read.Where(r => r.Found).Select(r => r.Page.PageId)] : null,
            RequestedPages = requested,
        };
    }

    /// <summary>Reads a case folder; the source folder is never written.</summary>
    public static CaseInput Read(string folder) =>
        ReadExport(CaseExport.Of(Directory.GetFiles(folder).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f)))));

    /// <summary>A missing Profile file is not a problem here: that candidate is NOT_EVALUATED.</summary>
    public static (string File, string Problem)? RequiredFileProblem(IReadOnlyCollection<string> names, string? subjectCategory)
    {
        var caseFiles = names.Count(IsCaseInfoFile);
        if (caseFiles != 1) return (CaseInfoFile, caseFiles == 0 ? CaseInputException.Missing : CaseInputException.Duplicate);
        if (subjectCategory is null) return null;
        var subjectFile = SubjectFileOf(subjectCategory);
        return names.Contains(subjectFile) ? null : (subjectFile, CaseInputException.Missing);
    }

    private static string SubjectFileOf(string subjectCategory) => subjectCategory == CustomerCategory ? CustomerFile : RelatedPartyFile;

    private static void Require(CaseExport export, string? subjectCategory)
    {
        if (RequiredFileProblem(export.Names, subjectCategory) is var (file, problem))
            throw new CaseInputException(file, null, problem, $"{file}: {problem}");
    }

    private static T ReadOrMalformed<T>(string file, Func<T> read) => CaseInputException.ReadOrMalformed(file, read);

    /// <summary>A file's text: strict UTF-8 without a leading byte order mark, else Big5 with <paramref name="fallback"/> set.</summary>
    public static string Decode(byte[] bytes, out bool fallback) => CaseExport.Decode(bytes, out fallback);

    /// <param name="retrievedProfileIds">The list search's candidates: their Profile and news files are read like a table row's.</param>
    private static CaseInput ReadExport(CaseExport export, IEnumerable<string>? retrievedProfileIds = null)
    {
        Require(export, null);
        var caseFile = export.Names.Single(IsCaseInfoFile);
        var (subjectRow, rows, records, caseFindings) = ReadOrMalformed(caseFile, () => ReadCaseTable(export.Lines(caseFile)));
        Require(export, subjectRow.Category);

        var subject = ReadSubject(export, subjectRow);
        var caseLevelFindingsShownOnEveryHit = caseFindings.Concat(export.Findings).Concat(export.UnsupportedAttachments());
        subject = subject with { Findings = [.. subject.Findings, .. caseLevelFindingsShownOnEveryHit] };

        var profileIds = rows.Select(r => r.ProfileId).Concat(retrievedProfileIds ?? []).Distinct().ToList();
        var profiles = ReadPerProfileFilesPresent(export, profileIds, "名單資料", (id, file) => OfItsFile(id, file, ParseProfile(export.Text(file))));
        var read = profileIds
            .Select(id => (id, Items: NewsFilesOf(export, id).Select(file => (File: file, Item: ReadOrMalformed(file, () => ReadNews(id, export.Lines(file))))).ToList()))
            .Where(x => x.Items.Count > 0)
            .ToList();
        var news = read.ToDictionary(x => x.id, x => (IReadOnlyList<NewsItem>)[.. x.Items.Select(i => i.Item)]);
        // A news file whose header date could not be read (none in the header, or an impossible one): its text is kept
        // whole, header lines included, so the unread header is disclosed rather than silently read as body.
        var unreadHeaders = read.SelectMany(x => x.Items).Where(i => i.Item.PublishedOn is null).Select(i => $"{Unparseable}:{i.File}:header").ToList();
        if (unreadHeaders.Count > 0) subject = subject with { Findings = [.. subject.Findings, .. unreadHeaders] };
        return new CaseInput(subject, rows, profiles, news, ImportedDecisions(subjectRow, rows, records)) { SourceHashes = export.SourceHashes };
    }

    public const string ProfileIdMismatch = "PROFILE_ID_MISMATCH";
    public const string NotInCaseTable = "NOT_IN_CASE_TABLE";

    /// <summary>A Profile file describes the Profile its name gives (full-width digits read as half-width): one whose body declares another Profile_ID is an input error.</summary>
    private static SourceProfile OfItsFile(string profileId, string file, SourceProfile profile) =>
        Core.Retrieval.ProfileKeys.KeyOf(CjkText.HalfWidth(profile.ProfileKey)) == Core.Retrieval.ProfileKeys.KeyOf(CjkText.HalfWidth(profileId))
            ? profile with { ProfileKey = Core.Retrieval.ProfileKeys.KeyOf(profileId) }
            : throw new CaseInputException(file, null, ProfileIdMismatch,
                $"{file} declares Profile_ID {Core.Retrieval.ProfileKeys.IdOf(profile.ProfileKey)}, not {profileId}.");

    /// <summary>
    /// The list search's guard on a request's files (identity-adjudication.md#the-list-search-of-a-case): with searchList, a
    /// Profile or news file (名單資料_&lt;id&gt;, 新聞資訊_&lt;id&gt;, 新聞資訊&lt;n&gt;_&lt;id&gt;) is accepted only for a row of the
    /// candidate table, so the text of a Profile only the search found always comes from the list database.
    /// </summary>
    public static void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames)
    {
        var rows = input.Rows.Select(r => r.ProfileId).ToHashSet(StringComparer.Ordinal);
        foreach (var name in requestFileNames.Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal))
            if (Core.Retrieval.ProfileFileNames.Parse(name) is { } file && !rows.Contains(file.ProfileId))
                throw new CaseInputException(name, null, NotInCaseTable,
                    $"{name} is for Profile {file.ProfileId}, which is no row of the candidate table; with searchList a Profile found only by the search is read from the list database.");
    }

    private static bool IsCaseInfoFile(string name) => name.StartsWith(CaseInfoPrefix, StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal);

    private static ScreenedSubject ReadSubject(CaseExport export, SubjectRow subjectRow) =>
        subjectRow.Category == CustomerCategory
            ? ReadOrMalformed(CustomerFile, () => ReadCustomer(export))
            : ReadOrMalformed(RelatedPartyFile, () => ReadRelatedParty(export.Lines(RelatedPartyFile), subjectRow.Category, subjectRow.ReferenceNumber));

    private static Dictionary<string, T> ReadPerProfileFilesPresent<T>(CaseExport export, IEnumerable<string> profileIds, string filePrefix, Func<string, string, T> read) =>
        profileIds
            .Select(id => (id, file: $"{filePrefix}_{id}.txt"))
            .Where(x => export.Contains(x.file))
            .ToDictionary(x => x.id, x => ReadOrMalformed(x.file, () => read(x.id, x.file)));

    private static List<ImportedDecision> ImportedDecisions(SubjectRow subjectRow, List<CandidateRow> rows, List<string> records)
    {
        var imported = new List<ImportedDecision>();
        if (subjectRow.ListMatch is { } listMatch) imported.Add(new(ListMatchField, listMatch));
        // Each candidate's own decision and reason, so a measurement can set them against the hit of that Profile.
        imported.AddRange(rows
            .SelectMany(r => new[] { (Field: ListMatchField, Value: r.LegacyDecision, r.ProfileId), (Field: "理由", Value: r.LegacyReason, r.ProfileId) })
            .Where(x => x.Value is not null)
            .Distinct()
            .Select(x => new ImportedDecision(x.Field, x.Value!, ProfileId: x.ProfileId)));
        imported.AddRange(records.Select(r => new ImportedDecision(ProcessingRecord, r)));
        return imported;
    }

    public const string UnsupportedAttachment = CaseExport.UnsupportedAttachment;
    private const string LegacyRecordBoundaryUnclear = "LEGACY_RECORD_BOUNDARY_UNCLEAR";
    private const string Unparseable = Findings.Unparseable;
    private const string FieldConflict = Findings.FieldConflict;
    private const string Ambiguous = Findings.Ambiguous;
    private const string FieldAbsent = "FIELD_ABSENT";
    private const string FieldBlank = "FIELD_BLANK";
    public const string PlaceholderDash = "PLACEHOLDER_DASH";
    private const string PlaceholderText = "PLACEHOLDER_TEXT";
    private const string Malformed = "MALFORMED";
    private const string ProcessingRecord = "客戶檢核處理紀錄";
    private const string ListMatchField = "是否符合名單";

    private static readonly string[] CustomerFields = ["本地名稱", "客戶名稱", "性別", "出生日期", "國籍 1", "證件號碼"];
    private static readonly string[] RelatedPartyFields = ["姓名/名稱", "性別", "出生日期", "國籍", "證件號碼"];

    private static IEnumerable<string> MissingFieldFindings(IEnumerable<(string Field, bool Present, string? Raw)> fields) =>
        fields.Where(f => !f.Present || SourceValues.NullIfPlaceholder(f.Raw) is null).Select(f =>
            !f.Present ? $"{FieldAbsent}:{f.Field}"
            : string.IsNullOrWhiteSpace(f.Raw) ? $"{FieldBlank}:{f.Field}"
            : SourceValues.IsDash(f.Raw!) ? $"{PlaceholderDash}:{f.Field}"
            : $"{PlaceholderText}:{f.Field}");

    private static PartialDate? Date(string field, string? raw, List<string> findings)
    {
        var d = PartialDate.Parse(raw);
        if (d is null && raw is not null) findings.Add($"{Unparseable}:{field}");
        return d;
    }

    // A name field's value that is not a name (NameComparison.IsName: digits only, a document number's form) is missing,
    // with UNPARSEABLE and the field; a placeholder is already gone, with its own finding. A label before a name or two names
    // in one cell are kept as written.
    private static string? Name(string field, string? value, List<string> findings)
    {
        if (value is null || NameComparison.IsName(value)) return value;
        findings.Add($"{Unparseable}:{field}");
        return null;
    }

    private sealed record SubjectRow(string Category, string? ReferenceNumber, string? ListMatch);

    // ponytail: the two-row header expansion is an unconfirmed assumption (open question): a parent label with sub-labels
    // spans them in order, 是否符合名單？ → 全不符合, 全符合 and Name Property → PEP, 黑名單, 負面新聞. GC-11 and GC-12 show this
    // header but no flag values; confirm with an export that has flags set.
    private static readonly Dictionary<string, string[]> SubHeaders = new()
    {
        ["是否符合名單？"] = ["全不符合", "全符合"],
        ["Name Property"] = ["PEP", "黑名單", "負面新聞"],
    };

    private static readonly string[] RequiredCandidateColumns = ["編號", "姓名/名稱", "名單資料編號", "理由", "Is RCA?"];

    private const int SubjectRowLine = 1;
    private const int SubjectCategoryColumn = 2;
    private const int ReferenceNumberColumn = 3;
    private const int ListMatchColumn = 5;
    private const string CandidateSection = "疑似符合的名單資料";

    private sealed record CandidateHeader(string[] Columns, bool FlagsReadable, int FirstRowLine, int MinCells);

    private static string[] Cells(string line) => line.Split('\t').Select(c => c.Trim()).ToArray();

    private static bool IsNumberedRow(string[] cells) => int.TryParse(CjkText.HalfWidth(cells[0]), out _);

    private static (SubjectRow, List<CandidateRow>, List<string> Records, List<string> Findings) ReadCaseTable(string[] lines)
    {
        var subject = ReadSubjectRow(lines[SubjectRowLine]);

        var sectionStart = Array.FindIndex(lines, l => l.StartsWith(CandidateSection, StringComparison.Ordinal));
        if (sectionStart < 0 || sectionStart + 1 >= lines.Length)
            throw new CaseInputException(CaseInfoFile, CandidateSection, CaseInputException.MissingSection, "案件資訊 has no 疑似符合的名單資料 section");
        var recordStart = Array.FindIndex(lines, l => l.Trim().StartsWith(ProcessingRecord, StringComparison.Ordinal));
        var sectionEnd = recordStart < 0 ? lines.Length : recordStart;

        var findings = new List<string>();
        var header = ReadCandidateHeader(lines, sectionStart, sectionEnd, findings);
        var rows = new List<CandidateRow>();
        for (var i = header.FirstRowLine; i < sectionEnd; i++)
            if (!string.IsNullOrWhiteSpace(lines[i]) && ReadCandidateRow(Cells(lines[i]), header, lineNumber: i + 1, findings) is { } row)
                rows.Add(row);

        var (records, recordFindings) = recordStart < 0 ? (new List<string>(), new List<string>()) : ReadProcessingRecord(lines[(recordStart + 1)..]);
        return (subject, rows, records, [.. findings, .. recordFindings]);
    }

    private static SubjectRow ReadSubjectRow(string line)
    {
        var cells = line.Split('\t');
        return new SubjectRow(
            cells[SubjectCategoryColumn].Trim(),
            SourceValues.NullIfPlaceholder(cells.ElementAtOrDefault(ReferenceNumberColumn)),
            SourceValues.NullIfPlaceholder(cells.ElementAtOrDefault(ListMatchColumn)));
    }

    private static CandidateHeader ReadCandidateHeader(string[] lines, int sectionStart, int sectionEnd, List<string> findings)
    {
        var header = Cells(lines[sectionStart + 1]);
        var secondLine = sectionStart + 2;
        // A second header row: sub-labels only (the .txt export), or the whole row with parent labels carried down (HTML rowspan).
        var sub = secondLine < sectionEnd && lines[secondLine].Trim().Length > 0 && !IsNumberedRow(Cells(lines[secondLine])) ? Cells(lines[secondLine]) : null;
        var columns = sub is null ? header
            : sub.Length == header.Length ? sub
            : header.SelectMany(h => SubHeaders.TryGetValue(h, out var kids) ? kids : [h]).ToArray();
        var flagsReadable = sub is null || sub.Where(c => !header.Contains(c)).SequenceEqual(header.Distinct().Where(SubHeaders.ContainsKey).SelectMany(h => SubHeaders[h]));
        if (!flagsReadable) findings.Add($"{Unparseable}:candidate_header");
        if (RequiredCandidateColumns.FirstOrDefault(r => !columns.Contains(r)) is { } absent)
            throw new CaseInputException(CaseInfoFile, CandidateSection, CaseInputException.MissingColumn, $"疑似符合的名單資料 has no {absent} column");
        var minCells = RequiredCandidateColumns.Max(r => Array.IndexOf(columns, r)) + 1;
        var firstRowLine = sub is null ? secondLine : secondLine + 1;
        return new CandidateHeader(columns, flagsReadable, firstRowLine, minCells);
    }

    private static CandidateRow? ReadCandidateRow(string[] cells, CandidateHeader header, int lineNumber, List<string> findings)
    {
        if (cells.Length < header.MinCells || !IsNumberedRow(cells))
        {
            findings.Add($"{Unparseable}:candidate_row:{lineNumber}");
            return null;
        }
        string? Column(string name) => Array.IndexOf(header.Columns, name) is var k and >= 0 ? cells.ElementAtOrDefault(k) : null;
        var wider = cells.Length > header.Columns.Length;
        if (wider) findings.Add($"{Unparseable}:candidate_row:{lineNumber}");
        var rca = wider ? FlagValue.Unparseable : SourceValues.Flag(Column("Is RCA?"));
        var flags = wider || !header.FlagsReadable ? new ListFlags(FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable, rca)
            : new ListFlags(SourceValues.Flag(Column("PEP")), SourceValues.Flag(Column("黑名單")), SourceValues.Flag(Column("負面新聞")), rca);
        // The row's own 是否符合名單？ cells as written: the one column, or its 全不符合 and 全符合 sub-columns.
        var decision = string.Join(" | ", ListMatchColumns.Select(Column).Select(SourceValues.NullIfPlaceholder).OfType<string>());
        return new CandidateRow(Column("姓名/名稱")!, CjkText.HalfWidth(Column("名單資料編號")!), SourceValues.NullIfPlaceholder(Column("理由")), rca == FlagValue.Yes, flags,
            decision.Length > 0 ? decision : null);
    }

    private static readonly string[] ListMatchColumns = ["是否符合名單？", "全不符合", "全符合"];

    private static (List<string>, List<string>) ReadProcessingRecord(string[] lines)
    {
        var body = lines.SkipWhile(string.IsNullOrWhiteSpace).ToList();
        var table = body.TakeWhile(l => l.Contains('\t', StringComparison.Ordinal)).ToList();
        var textAfterTable = body.Skip(table.Count).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var records = table.Skip(1).Select(l => string.Join(" | ", l.Split('\t').Select(c => c.Trim()).Where(c => c.Length > 0))).ToList();
        var headingWithoutRows = table.Count < 2;
        var boundaryUnclear = headingWithoutRows || textAfterTable.Count > 0;
        return (records, boundaryUnclear ? [LegacyRecordBoundaryUnclear] : []);
    }

    private static readonly HashSet<string> CustomerLabels =
    [
        "基本資料", "詳細資料", "客戶號碼", "客戶別名", "性別", "年收入", "稅號/統一編號", "客戶名稱", "出生日期", "證件種類", "國籍 1",
        "發照地", "本地名稱", "出生地點", "證件號碼", "國籍 2", "客戶類型", "職業", "職位", "職稱", "開戶日期",
    ];

    private static readonly string[] OptionalCustomerFields = ["客戶別名", "國籍 2", "證件種類", "發照地"];
    private static readonly string[] OptionalRelatedPartyFields = ["證件種類", "發照地"];

    private const int MinTaxIdLength = 8;

    // Customer files: label line followed by value line; a blank value shows as the next label.
    private static ScreenedSubject ReadCustomer(CaseExport export)
    {
        var background = export.Lines(CustomerFile).Select(l => l.Trim()).ToArray();
        string? RawValue(string label)
        {
            var at = Array.IndexOf(background, label);
            if (at < 0 || at + 1 >= background.Length) return null;
            var next = background[at + 1];
            return CustomerLabels.Contains(next) ? string.Empty : next;
        }
        string? Value(string label) => SourceValues.NullIfPlaceholder(RawValue(label));

        var findings = MissingFieldFindings(CustomerFields.Select(f => (f, Array.IndexOf(background, f) >= 0, RawValue(f)))).ToList();
        findings.AddRange(MissingFieldFindings(OptionalCustomerFields
            .Where(f => Array.IndexOf(background, f) >= 0).Select(f => (f, true, RawValue(f)))));
        // 客戶別名 is a name form of the customer, compared with the Profile's names like the others; "-" is no alias.
        var aliases = new[] { Name("客戶別名", Value("客戶別名"), findings) }.OfType<string>().ToList();
        var names = new[] { Name("本地名稱", Value("本地名稱"), findings), Name("客戶名稱", Value("客戶名稱"), findings) }.OfType<string>().Concat(aliases).Distinct().ToList();
        var nationalities = ReadCountries("國籍 1", RawValue("國籍 1"), findings, strict: true)
            .Concat(ReadCountries("國籍 2", RawValue("國籍 2"), findings, strict: true)).Distinct().ToList();
        var taxId = Value("稅號/統一編號") switch
        {
            null => null,
            var t when t.Length < MinTaxIdLength => new FieldValue(t, ValueState.Ambiguous, Malformed),
            var t => new FieldValue(t, ValueState.Present),
        };

        var addresses = export.Contains(ContactFile) ? ReadOrMalformed(ContactFile, () => ReadContactAddresses(export.Lines(ContactFile), findings)) : [];

        var dob = Date("出生日期", Value("出生日期"), findings);
        var opened = Date("開戶日期", Value("開戶日期"), findings);

        return new ScreenedSubject(
            SubjectRole.Customer, null, names, ReadGender(RawValue("性別"), findings), dob,
            nationalities, ReadDocument(DocumentType(Value("證件種類")), RawValue("證件號碼"), RawValue("發照地"), "發照地", findings, Value("證件種類")),
            null, taxId, Occupation(Value("職業")), Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: Value("客戶類型"))
        {
            Relatives = export.Contains(RelatedPartyFile) ? ReadOrMalformed(RelatedPartyFile, () => RelatedPeople(export.Lines(RelatedPartyFile))) : null,
            Aliases = aliases,
            Title = Value("職位") ?? Value("職稱"),
            BirthPlace = Value("出生地點"),
            AccountOpenedOn = opened,
        };
    }

    private const string RelatedPartyName = "姓名/名稱";
    private const string RelatedPartyRelation = "關聯人";

    // The customer's own Case with the related-party file: each party in it (a legal person's senior managers) is someone
    // the customer names. The file says no relation, so all carry 關聯人.
    // ponytail: one block per 姓名/名稱 key is assumed; no sample has a customer Case with this file yet.
    private static List<Relative> RelatedPeople(string[] lines)
    {
        // One entry a block, opened by its name; a block without a name is no one (null): its 類型 must not land on the person
        // before it.
        var blocks = new List<Relative?>();
        foreach (var (key, value) in ReadKeyValueLines(lines))
        {
            if (key == RelatedPartyName)
                blocks.Add(SourceValues.NullIfPlaceholder(value) is { } name ? new Relative(name, RelatedPartyRelation) : null);
            else if (key == "類型" && blocks.Count > 0 && blocks[^1] is { } person && SourceValues.NullIfPlaceholder(value) is { } type)
                blocks[^1] = person with { IsEntity = ScreenedSubject.IsEntityType(type) };
        }
        return [.. blocks.OfType<Relative>()];
    }

    private const string CountryHeadingSuffix = "(國家)";

    private static bool IsCountryHeading(string line) => line.EndsWith(CountryHeadingSuffix, StringComparison.Ordinal);

    // Contact file: a "<role>(國家)" heading, then "地址" and the address, then the block's own "國家" label and value.
    private static List<Address> ReadContactAddresses(string[] lines, List<string> findings)
    {
        var contact = lines.Select(l => l.Trim()).ToArray();
        var addresses = new List<Address>();
        for (var i = 0; i + 2 < contact.Length; i++)
            if (IsCountryHeading(contact[i]) && contact[i + 1] == "地址" && SourceValues.NullIfPlaceholder(contact[i + 2]) is { } raw)
                addresses.Add(MakeAddress(contact[i][..^CountryHeadingSuffix.Length], raw, BlockCountry(contact, i), findings));
        return addresses;
    }

    private static string? BlockCountry(string[] contact, int heading)
    {
        var nextHeading = Array.FindIndex(contact, heading + 1, IsCountryHeading);
        var blockEnd = nextHeading < 0 ? contact.Length : nextHeading;
        var afterAddress = heading + 3;
        var countryLabel = Array.FindIndex(contact, afterAddress, blockEnd - afterAddress, l => l == "國家");
        return countryLabel >= 0 && countryLabel + 1 < contact.Length ? SourceValues.NullIfPlaceholder(contact[countryLabel + 1]) : null;
    }

    private static List<string> AddressFindings(List<Address> addresses, bool duplicated, List<string> findings)
    {
        if (duplicated) findings.Add(Findings.DuplicatedAddressLine);
        findings.AddRange(addresses.Where(a => a.Conflict).Select(a => $"{FieldConflict}:{a.Role}").Distinct());
        return findings;
    }

    private const string ReferenceKey = "參考號碼";
    private const string RelatedPartyNotFound = "RELATED_PARTY_NOT_FOUND";

    /// <summary>
    /// The subject's own block of the related-party file, bound before any field is read: a 參考號碼 key opens a block, and the
    /// subject's is the one whose 參考號碼 is the case table's 關聯方參考號碼 (full-width folded). The key is required: none (no
    /// reference in the table, no block with it, a block without 參考號碼): no field, with RELATED_PARTY_NOT_FOUND. Two that
    /// differ, a key repeated inside the block (a second 姓名/名稱, 出生日期 …), or another 參考號碼 line in any spelling inside
    /// it: no field, with AMBIGUOUS:參考號碼.
    /// </summary>
    private static (List<(string Key, string? Value)> Fields, string? Finding) SubjectBlock(List<(string Key, string? Value)> fields, string? reference)
    {
        var blocks = new List<List<(string Key, string? Value)>> { new() };
        foreach (var field in fields)
        {
            if (field.Key == ReferenceKey && blocks[^1].Count > 0) blocks.Add([]);
            blocks[^1].Add(field);
        }
        static string? Fold(string? r) => SourceValues.NullIfPlaceholder(r) is { } v ? TextFolding.HalfWidthAscii(v).Trim() : null;
        string? BlockReference(List<(string Key, string? Value)> b) => b.Count > 0 && b[0].Key == ReferenceKey ? Fold(b[0].Value) : null;
        var mine = Fold(reference) is { } wanted ? blocks.Where(b => BlockReference(b) == wanted).ToList() : [];
        if (mine.Count == 0) return ([], RelatedPartyNotFound);
        // Every key is read once (a second address is its own key, 永久地址 2), so a repeated key, or a reference in any
        // other spelling, inside the block is another party's line that lost its own boundary.
        var block = mine[0];
        var spills = block.GroupBy(f => f.Key).Any(g => g.Count() > 1) || block.Skip(1).Any(f => f.Key.StartsWith(ReferenceKey, StringComparison.Ordinal));
        return mine.Skip(1).Any(b => !b.SequenceEqual(block)) || spills ? ([], $"{Ambiguous}:{ReferenceKey}") : (block, null);
    }

    private static ScreenedSubject ReadRelatedParty(string[] lines, string relationship, string? referenceNumber)
    {
        var (fields, blockFinding) = SubjectBlock(ReadKeyValueLines(lines), referenceNumber);
        var firstByKey = fields.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value); // one lookup per field, not a scan
        string? RawValue(string key) => firstByKey.GetValueOrDefault(key);
        string? Value(string key) => SourceValues.NullIfPlaceholder(RawValue(key));

        var findings = new[] { blockFinding }.OfType<string>().Concat(MissingFieldFindings(RelatedPartyFields.Select(k => (k, firstByKey.ContainsKey(k), RawValue(k))))).ToList();
        findings.AddRange(MissingFieldFindings(OptionalRelatedPartyFields.Where(firstByKey.ContainsKey).Select(f => (f, true, RawValue(f)))));
        var addresses = fields
            .Where(f => f.Value is not null && AddressKey().IsMatch(f.Key))
            .Select(f =>
            {
                var role = AddressKey().Match(f.Key).Groups[1].Value;
                return MakeAddress(role, f.Value!, RawValue(role + CountryHeadingSuffix), findings);
            })
            .ToList();
        var dob = Date("出生日期", Value("出生日期"), findings);
        // A legal person's registration number takes its country from 發照地 only: stated or unknown, never presumed TW.
        var partyType = Value("類型");

        return new ScreenedSubject(
            SubjectRole.RelatedParty, relationship, new[] { Name("姓名/名稱", Value("姓名/名稱"), findings) }.OfType<string>().ToList(),
            ReadGender(RawValue("性別"), findings), dob,
            ReadCountries("國籍", RawValue("國籍"), findings, strict: true),
            ReadDocument(DocumentType(Value("證件種類"), partyType), RawValue("證件號碼"), RawValue("發照地"), "發照地", findings, Value("證件種類")),
            referenceNumber, null, null, Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: partyType);
    }

    // Related-party file: "key ：" (or "key :") lines, the value on the following line(s) joined with a space; an empty value is followed directly by the next key.
    private static List<(string Key, string? Value)> ReadKeyValueLines(string[] lines)
    {
        var fields = new List<(string Key, string? Value)>();
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.EndsWith('：') || trimmed.EndsWith(':')) fields.Add((trimmed[..^1].Trim(), null));
            // A reference written with its value on one line (參考號碼：R1) is kept as a key of its own, never joined into a value.
            else if (trimmed.StartsWith(ReferenceKey, StringComparison.Ordinal)) fields.Add((trimmed, null));
            else if (fields.Count > 0 && trimmed.Length > 0) fields[^1] = (fields[^1].Key, fields[^1].Value is { } v ? $"{v} {trimmed}" : trimmed);
        }
        return fields;
    }

    [GeneratedRegex("^(永久地址|通訊位址) \\d$")]
    private static partial Regex AddressKey();

    private static Address MakeAddress(string role, string raw, string? countryField, List<string> findings)
    {
        if (TaiwanAddresses.IsPostalCodeOnly(raw)) return new Address(role, raw, null, null, ValueState.Ambiguous, Findings.PostalCodeOnly);
        var (normalized, finding) = TaiwanAddresses.Normalize(raw);
        var textNamesTaiwanCity = TaiwanCity().IsMatch(normalized);
        var countryFromText = textNamesTaiwanCity ? "TW" : null;
        var country = countryField is null ? countryFromText : Country($"{role}{CountryHeadingSuffix}", countryField, findings);
        var fieldContradictsText = country is not null && countryField is not null && (country == "TW" ? !raw.Any(CjkText.IsCjk) : textNamesTaiwanCity);
        return new Address(role, raw, normalized, country, ValueState.Present, finding) { Conflict = fieldContradictsText };
    }

    private static string? Country(string field, string? raw, List<string> findings)
    {
        var (codes, ambiguous) = ReadCountryCell(field, raw, findings, single: true);
        return !ambiguous && codes is [var code] ? code : null;
    }

    private static IReadOnlyList<string> ReadCountries(string field, string? raw, List<string> findings, bool strict = false) =>
        ReadCountryCell(field, raw, findings, strict: strict).Codes;

    // A country field reads a country code before placeholders: NA there is Namibia, not "not available". Strict for a
    // country a deciding rule rests on (an identifier's jurisdiction, a nationality, a citizenship).
    private static (IReadOnlyList<string> Codes, bool Ambiguous) ReadCountryCell(string field, string? raw, List<string> findings, bool single = false, bool strict = false)
    {
        var (codes, ambiguous) = SourceValues.CountryValues(raw, strict);
        ambiguous |= single && codes.Count > 1;
        if (ambiguous) findings.Add($"{Ambiguous}:{field}");
        else if (codes.Count == 0 && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{PlaceholderText}:{field}");
        return (codes, ambiguous);
    }

    private static Gender? ReadGender(string? raw, List<string> findings)
    {
        var value = SourceValues.Gender(raw);
        if (value is null && SourceValues.NullIfPlaceholder(raw) is not null) findings.Add($"{Unparseable}:性別");
        return value;
    }

    [GeneratedRegex("^\\d{0,6}\\s?(?:[台臺]北|新北|桃園|[台臺]中|[台臺]南|高雄|基隆|新竹|嘉義)市|^\\d{0,6}\\s?(?:新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|[台臺]東|澎湖|金門|連江)縣")]
    private static partial Regex TaiwanCity();

    private static List<Address> Dedupe(List<Address> addresses, out bool duplicated)
    {
        var result = addresses.DistinctBy(a => (a.Role, a.Raw)).ToList();
        duplicated = result.Count < addresses.Count;
        return result;
    }

    private const string RegistrationNumberType = "REGISTRATION_NUMBER";

    // The export's document labels; whether a party's label names a registration number is Core's question
    // (ScreenedSubject.IsRegistrationNumber), asked with the party type as read. The customer's document is never one here.
    private static string? DocumentType(string? raw, string? partyType = null) => raw switch
    {
        "身分證統一編號" => "TW_NATIONAL_ID",
        "居留證" => "TW_RESIDENT_CERTIFICATE",
        "護照" => "PASSPORT",
        _ when ScreenedSubject.IsRegistrationNumber(partyType, raw) => RegistrationNumberType,
        _ => raw,
    };

    // An identifier's issuing country is read strictly (SourceValues.CountryValues).
    private static Document? ReadDocument(string? type, string? rawNumber, string? rawCountry, string countryField, List<string> findings, string? written)
    {
        var (countries, ambiguous) = ReadCountryCell(countryField, rawCountry, findings, single: true, strict: true);
        return ReadDocument(type, rawNumber, !ambiguous && countries is [var code] ? code : null, ambiguous, findings, written);
    }

    // A registration number keeps the label it came with (TypeAsWritten): only a uniform-number label lets it conclude.
    private static Document? ReadDocument(string? type, string? rawNumber, string? country, bool ambiguous, List<string> findings, string? written)
    {
        if (SourceValues.NullIfPlaceholder(rawNumber) is not { } number) return null;
        if (DocumentNumbers.ComparableKey(number, type) is null) findings.Add($"{Unparseable}:證件號碼");
        return new Document(type, number, country) { IssuingCountryAmbiguous = ambiguous, TypeAsWritten = type == RegistrationNumberType ? written : null };
    }

    private static string? Occupation(string? raw) => raw is null ? null : TrailingCode().Replace(raw, "");

    [GeneratedRegex("\\(\\d+\\)$")]
    private static partial Regex TrailingCode();
}
