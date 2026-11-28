using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Pages;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Html;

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
    private const char ByteOrderMark = '\uFEFF';

    public static CaseInput ReadFiles(IReadOnlyDictionary<string, string> files) =>
        ReadFiles(files.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value)));

    /// <summary>The export files, and the received pages a Case was given (<see cref="PageSnapshots"/>, never a client's upload).</summary>
    public static CaseInput ReadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        var pages = files.Where(f => PageSnapshots.IsFile(f.Key)).OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
        var input = ReadExport(CaseExport.Of(files.Where(f => !PageSnapshots.IsFile(f.Key)).Select(f => (Path.GetFileName(f.Key), f.Value))));
        if (pages.Count == 0) return input;
        var hashes = new Dictionary<string, string>(input.SourceHashes!);
        foreach (var (name, bytes) in pages) hashes[Path.GetFileName(name)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        return input with
        {
            SourceHashes = hashes,
            Pages = [.. pages.Select(p => ReadOrMalformed(Path.GetFileName(p.Key), () => PageSnapshots.Read(Encoding.UTF8.GetString(p.Value))))],
        };
    }

    /// <summary>Reads a case folder; the source folder is never written.</summary>
    public static CaseInput Read(string folder) =>
        ReadExport(CaseExport.Of(Directory.GetFiles(folder).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f)))));

    /// <summary>A missing Profile file is not a problem here: that candidate is NOT_EVALUATED.</summary>
    public static (string File, string Problem)? RequiredFileProblem(IReadOnlyCollection<string> names, string? subjectCategory)
    {
        var caseFiles = names.Count(n => n.StartsWith(CaseInfoPrefix, StringComparison.Ordinal) && n.EndsWith(".txt", StringComparison.Ordinal));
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

    private static CaseInput ReadExport(CaseExport export)
    {
        Require(export, null);
        var caseFile = export.Names.Single(IsCaseInfoFile);
        var (subjectRow, rows, records, caseFindings) = ReadOrMalformed(caseFile, () => ReadCaseTable(export.Lines(caseFile)));
        Require(export, subjectRow.Category);

        var subject = ReadSubject(export, subjectRow);
        var caseLevelFindingsShownOnEveryHit = caseFindings.Concat(export.Findings).Concat(export.UnsupportedAttachments());
        subject = subject with { Findings = [.. subject.Findings, .. caseLevelFindingsShownOnEveryHit] };

        var profileIds = rows.Select(r => r.ProfileId).Distinct().ToList();
        var profiles = ReadPerProfileFilesPresent(export, profileIds, "名單資料", (_, file) => ParseProfile(export.Text(file)));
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

    // 新聞資訊_<id>.txt first, then 新聞資訊1_<id>.txt, 新聞資訊2_<id>.txt … by number: one Profile's news items in a stable order.
    private static List<string> NewsFilesOf(CaseExport export, string profileId) =>
        export.Names
            .Select(n => (Name: n, Match: NewsFileName().Match(n)))
            .Where(x => x.Match.Success && x.Match.Groups[2].Value == profileId)
            .OrderBy(x => x.Match.Groups[1].Value.Length == 0 ? -1 : int.Parse(x.Match.Groups[1].Value, CultureInfo.InvariantCulture))
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Name)
            .ToList();

    [GeneratedRegex("^新聞資訊(\\d{0,6})_(\\d+)\\.txt$", RegexOptions.IgnoreCase)]
    private static partial Regex NewsFileName();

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
    public const string LegacyRecordBoundaryUnclear = "LEGACY_RECORD_BOUNDARY_UNCLEAR";
    public const string Unparseable = Findings.Unparseable;
    public const string FieldConflict = "FIELD_CONFLICT";
    public const string Ambiguous = Findings.Ambiguous;
    public const string EncodingFallback = CaseExport.EncodingFallback;
    public const string FieldAbsent = "FIELD_ABSENT";
    public const string FieldBlank = "FIELD_BLANK";
    public const string PlaceholderDash = "PLACEHOLDER_DASH";
    public const string PlaceholderText = "PLACEHOLDER_TEXT";
    public const string Malformed = "MALFORMED";
    private const string ProcessingRecord = "客戶檢核處理紀錄";
    private const string ListMatchField = "是否符合名單";


    private static readonly string[] CustomerFields = ["本地名稱", "客戶名稱", "性別", "出生日期", "國籍 1", "證件號碼"];
    private static readonly string[] RelatedPartyFields = ["姓名/名稱", "性別", "出生日期", "國籍", "證件號碼"];

    private static IEnumerable<string> MissingFieldFindings(IEnumerable<(string Field, bool Present, string? Raw)> fields) =>
        fields.Where(f => !f.Present || (IsCountryField(f.Field) ? SourceValues.NullIfPlaceholderCountry(f.Raw) : SourceValues.NullIfPlaceholder(f.Raw)) is null).Select(f =>
            !f.Present ? $"{FieldAbsent}:{f.Field}"
            : string.IsNullOrWhiteSpace(f.Raw) ? $"{FieldBlank}:{f.Field}"
            : SourceValues.IsDash(f.Raw!) ? $"{PlaceholderDash}:{f.Field}"
            : $"{PlaceholderText}:{f.Field}");

    // A country field reads a country code before placeholders: NA there is Namibia, not "not available".
    private static bool IsCountryField(string field) =>
        field is "國籍" or "國籍 1" or "國籍 2" or "發照地" || field.EndsWith(CountryHeadingSuffix, StringComparison.Ordinal);

    private static PartialDate? Date(string field, string? raw, List<string> findings)
    {
        var d = PartialDate.Parse(raw);
        if (d is null && raw is not null) findings.Add($"{Unparseable}:{field}");
        return d;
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
        // 客戶別名 is a name form of the customer, compared with the Profile's names like the others; "-" is no alias.
        var aliases = new[] { Value("客戶別名") }.OfType<string>().ToList();
        var names = new[] { Value("本地名稱"), Value("客戶名稱") }.OfType<string>().Concat(aliases).Distinct().ToList();
        // Country fields take the raw value: Country reads a code before treating the text as a placeholder.
        var nationalities = new[] { Country("國籍 1", RawValue("國籍 1"), findings), Country("國籍 2", RawValue("國籍 2"), findings) }.OfType<string>().ToList();
        var docNumber = Value("證件號碼");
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
            SubjectRole.Customer, null, names, SourceValues.Gender(Value("性別")), dob,
            nationalities, docNumber is null ? null : new Document(DocumentType(Value("證件種類")), docNumber, IssuingCountry(RawValue("發照地"), findings)),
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
        var people = new List<Relative>();
        var named = false; // a block without a name is no one: its 類型 must not land on the person before it
        foreach (var (key, value) in ReadKeyValueLines(lines))
        {
            if (key == RelatedPartyName)
            {
                named = SourceValues.NullIfPlaceholder(value) is not null;
                if (named) people.Add(new Relative(SourceValues.NullIfPlaceholder(value)!, RelatedPartyRelation));
            }
            else if (key == "類型" && named && SourceValues.NullIfPlaceholder(value) is { } type)
                people[^1] = people[^1] with { IsEntity = !ScreenedSubject.IsNaturalPersonType(type) };
        }
        return people;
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
        return countryLabel >= 0 && countryLabel + 1 < contact.Length ? SourceValues.NullIfPlaceholderCountry(contact[countryLabel + 1]) : null;
    }

    private static List<string> AddressFindings(List<Address> addresses, bool duplicated, List<string> findings)
    {
        if (duplicated) findings.Add(Findings.DuplicatedAddressLine);
        findings.AddRange(addresses.Where(a => a.Conflict).Select(a => $"{FieldConflict}:{a.Role}").Distinct());
        return findings;
    }

    private static ScreenedSubject ReadRelatedParty(string[] lines, string relationship, string? referenceNumber)
    {
        var fields = ReadKeyValueLines(lines);
        var firstByKey = fields.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value); // one lookup per field, not a scan
        string? RawValue(string key) => firstByKey.GetValueOrDefault(key);
        string? Value(string key) => SourceValues.NullIfPlaceholder(RawValue(key));

        var findings = MissingFieldFindings(RelatedPartyFields.Select(k => (k, firstByKey.ContainsKey(k), RawValue(k)))).ToList();
        var addresses = fields
            .Where(f => f.Value is not null && AddressKey().IsMatch(f.Key))
            .Select(f =>
            {
                var role = AddressKey().Match(f.Key).Groups[1].Value;
                return MakeAddress(role, f.Value!, RawValue(role + CountryHeadingSuffix), findings);
            })
            .ToList();
        var docNumber = Value("證件號碼");
        var dob = Date("出生日期", Value("出生日期"), findings);

        return new ScreenedSubject(
            SubjectRole.RelatedParty, relationship, new[] { Value("姓名/名稱") }.OfType<string>().ToList(),
            SourceValues.Gender(Value("性別")), dob,
            new[] { Country("國籍", RawValue("國籍"), findings) }.OfType<string>().ToList(),
            docNumber is null ? null : new Document(DocumentType(Value("證件種類")), docNumber, IssuingCountry(RawValue("發照地"), findings)),
            referenceNumber ?? Value("參考號碼"), null, null, Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: Value("類型"));
    }

    // Related-party file: "key ：" (or "key :") lines, the value on the following line(s) joined with a space; an empty value is followed directly by the next key.
    private static List<(string Key, string? Value)> ReadKeyValueLines(string[] lines)
    {
        var fields = new List<(string Key, string? Value)>();
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.EndsWith('：') || trimmed.EndsWith(':')) fields.Add((trimmed[..^1].Trim(), null));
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
        if (SourceValues.NullIfPlaceholderCountry(raw) is not { } value) return null;
        var code = SourceValues.Country(value);
        if (code is null) findings.Add($"{Ambiguous}:{field}");
        return code;
    }

    [GeneratedRegex("^\\d{0,6}\\s?(?:[台臺]北|新北|桃園|[台臺]中|[台臺]南|高雄|基隆|新竹|嘉義)市|^\\d{0,6}\\s?(?:新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|[台臺]東|澎湖|金門|連江)縣")]
    private static partial Regex TaiwanCity();

    private static List<Address> Dedupe(List<Address> addresses, out bool duplicated)
    {
        var result = addresses.DistinctBy(a => (a.Role, a.Raw)).ToList();
        duplicated = result.Count < addresses.Count;
        return result;
    }

    private static string? DocumentType(string? raw) => raw switch
    {
        "身分證統一編號" => "TW_NATIONAL_ID",
        "居留證" => "TW_RESIDENT_CERTIFICATE",
        "護照" => "PASSPORT",
        _ => raw,
    };

    // "國家: [TW] Taiwan" → TW
    private static string? IssuingCountry(string? raw, List<string> findings) =>
        raw is not null && CountryCode().Match(raw) is { Success: true } m ? m.Groups[1].Value : Country("發照地", raw, findings);

    [GeneratedRegex(@"\[([A-Z]{2})\]")]
    private static partial Regex CountryCode();

    private static string BankDocumentTypeOfProfileId(string type, string? country) => (type.Trim().ToUpperInvariant(), country) switch
    {
        ("NATIONAL ID" or "NATIONAL IDENTIFICATION NUMBER", "TW") => "TW_NATIONAL_ID",
        ("RESIDENT CERTIFICATE", "TW") => "TW_RESIDENT_CERTIFICATE",
        ("PASSPORT" or "PASSPORT NO.", _) => "PASSPORT",
        ("REGISTRATION NUMBER" or "COMPANY REGISTRATION" or "COMPANY IDENTIFICATION NUMBER" or "統一編號", _) => "REGISTRATION_NUMBER",
        ("IMO" or "IMO NUMBER" or "IMO NO.", _) => "IMO_NUMBER",
        var (other, _) => other,
    };

    private static string? Occupation(string? raw) => raw is null ? null : TrailingCode().Replace(raw, "");

    [GeneratedRegex("\\(\\d+\\)$")]
    private static partial Regex TrailingCode();

    /// <summary>The text a Profile file's content hash is taken on: an HTML page converted, an export as it is.</summary>
    public static string ProfileExportText(string content) =>
        content.AsSpan().TrimStart([ByteOrderMark, ' ', '\t', '\r', '\n']).StartsWith('<') ? HtmlExport.ToExportText(content, HtmlExport.Kind.Profile) : content;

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
        var death = ReadDateOfDeath(dates, findings);
        var documents = ReadDocuments(tables);
        var official = ReadOfficialList(tables);
        var addressRows = tables.CompleteNumberedRows("地址", AddressRowCells);
        var citizenship = CountriesOfKind(countries, "Citizenship", findings);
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

        return new SourceProfile(
            ProfileKey: ProfileKeys.KeyOf(scalars[ProfileIdKey]),
            Gender: SourceValues.Gender(scalars.GetValueOrDefault("性別")),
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
            DateOfDeath: death is { Year: > 0 } ? death : null,
            RecordType: scalars.GetValueOrDefault("記錄類型", "Person"),
            AllegationCountries: allegation,
            OtherIdentifiers: otherIds,
            ResidenceCountries: residence,
            Deceased: deceased,
            Notes: notes);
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
        var scalars = new Dictionary<string, string>();
        var tables = new Dictionary<string, List<string[]>>();
        string? section = null;
        NotesLines? notes = null;
        var inNotes = false;
        var all = content.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < all.Length; i++)
        {
            var line = all[i];
            // The vendor's free-text notes: "Watchlist ProfileNotes: …" on one line, or "ProfileNotes:" with the text on the
            // lines after it. They run until a known key of the Profile or a table section; a wrapped line that only looks
            // like a key (https://…, Charges: …, Keywords:) continues them.
            if (NotesStart().Match(line) is { Success: true } start)
            {
                notes = new NotesLines(i + 1, [start.Groups[1].Value.Trim()]);
                (inNotes, section) = (true, null);
                continue;
            }
            var m = KeyLine().Match(line);
            if (inNotes && !(m.Success && EndsNotes(m, all.ElementAtOrDefault(i + 1))))
            {
                notes!.Lines.Add(line.Trim());
                continue;
            }
            inNotes = false;
            if (m.Success)
            {
                var key = m.Groups[1].Value.Trim();
                var value = m.Groups[2].Value.Trim();
                if (value.Length > 0) { scalars[key] = value; section = null; }
                else { section = key; tables[key] = []; }
            }
            else if (section is not null && line.Contains('\t', StringComparison.Ordinal))
            {
                tables[section].Add(Cells(line));
            }
        }
        return (scalars, tables, notes);
    }

    [GeneratedRegex("^\\s*(?:Watchlist\\s+)?ProfileNotes\\s*[:：](.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex NotesStart();

    // The Profile's own keys (scalars and table sections); any other key line inside the notes is wrapped notes text.
    private static readonly HashSet<string> KnownProfileKeys =
        [ProfileIdKey, "記錄類型", "性別", DeceasedKey, "狀態", "關鍵字", "主要名稱", "拼寫變化", "國家資料", "日期", "職位", "地址", "身分證明", "其他識別碼", "名單資訊", "類別", "來源"];

    // Notes end at a known key or at any section key whose next line is a tab-separated table row. Any other key line
    // (備註：…, https:, Charges:) is notes text: an unknown scalar key after the notes is kept in them rather than lost.
    private static bool EndsNotes(Match key, string? next) =>
        KnownProfileKeys.Contains(key.Groups[1].Value.Trim())
        || (key.Groups[2].Value.Trim().Length == 0 && next?.Contains('\t', StringComparison.Ordinal) == true);

    // The labels the notes are written with, in the vendor's spelling; text before the first is kept without a label.
    [GeneratedRegex("(?<![^\\s])(Last Reviewed Date|Record Status|Comments|Keywords|People mentioned|Companies mentioned|Associated Entity Details|Profile)\\s*[:：]")]
    private static partial Regex NoteLabel();

    /// <summary>The notes are kept whole up to this many characters, a workbook cell's limit; beyond it they are cut with FIELD_TRUNCATED:ProfileNotes.</summary>
    public const int MaxNotesCharacters = 32_767;

    public const string FieldTruncated = "FIELD_TRUNCATED";

    private static ProfileNotes? ReadNotes(NotesLines? lines, string profileId, List<string> findings)
    {
        var raw = string.Join('\n', lines?.Lines.Where(l => l.Length > 0) ?? []);
        if (lines is null || raw.Length == 0) return null;
        if (raw.Length > MaxNotesCharacters)
        {
            raw = raw[..(char.IsHighSurrogate(raw[MaxNotesCharacters - 1]) ? MaxNotesCharacters - 1 : MaxNotesCharacters)];
            findings.Add($"{FieldTruncated}:ProfileNotes");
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

    private static List<string> ReadNames(ProfileTables tables)
    {
        var names = new List<string>();
        foreach (var key in new[] { "主要名稱", "拼寫變化" })
            foreach (var row in tables.Table(key).Where(r => IsNumberedRow(r) || r[0] == OriginalScriptNameRow))
            {
                var numbered = IsNumberedRow(row);
                if (row.Length < (numbered ? NumberedNameCells : OriginalScriptNameCells)) tables.Findings.Add($"{Unparseable}:{key}");
                else names.Add(numbered ? $"{row[2]} {row[1]}" : row[1]); // surname first, as the source lists it
            }
        return names;
    }

    private static List<PartialDate> ReadDatesOfBirth(List<string[]> dates, List<string> findings)
    {
        var raw = dates.Where(r => r[1] == "Date of Birth").Select(r => r.ElementAtOrDefault(2)).ToList();
        var parsed = raw.Select(PartialDate.Parse).OfType<PartialDate>().ToList();
        if (parsed.Count > 1) findings.Add(Findings.ProfileMultipleDob);
        if (parsed.Count < raw.Count) findings.Add($"{Unparseable}:Date of Birth");
        return parsed;
    }

    private static PartialDate? ReadDateOfDeath(List<string[]> dates, List<string> findings)
    {
        var rows = dates.Where(r => r[1] == "Date of Death").ToList();
        var death = rows.Select(r => PartialDate.Parse(r.ElementAtOrDefault(2))).FirstOrDefault(d => d is not null);
        if (rows.Count > 0 && death is null) findings.Add($"{Unparseable}:Date of Death");
        return death;
    }

    private static List<ProfileRole> ReadRoles(ProfileTables tables) =>
        tables.CompleteNumberedRows("職位", RoleRowCells)
            .Select(r => new ProfileRole(r[1], r[2], RoleDate(r.ElementAtOrDefault(3), tables.Findings), RoleDate(r.ElementAtOrDefault(4), tables.Findings)))
            .ToList();

    private static PartialDate? RoleDate(string? raw, List<string> findings)
    {
        var date = PartialDate.Parse(raw);
        if (date is null && SourceValues.NullIfPlaceholder(raw) is { } value && !IsOpenTermEndingInFutureYear(value)) findings.Add($"{Unparseable}:職位");
        return date;
    }

    private static bool IsOpenTermEndingInFutureYear(string value) =>
        value.Length >= 4 && int.TryParse(value[..4], out var year) && year > DateTime.UtcNow.Year;

    private static List<ProfileRelationship> ReadRelationships(ProfileTables tables) =>
        tables.All.Where(t => t.Value.FirstOrDefault()?.Contains(ProfileIdKey) == true)
            .SelectMany(t => tables.CompleteNumberedRows(t.Key, RelationshipRowCells, t.Value))
            .Select(r => new ProfileRelationship(r[1], r[2], r[4], r[3] == "Entity")).ToList();

    // ponytail: the ID table layout (編號 類型 號碼 國家) is assumed until an export shows one; no sample has it yet.
    private static List<Document> ReadDocuments(ProfileTables tables) =>
        tables.CompleteNumberedRows("身分證明", DocumentRowCells)
            .Select(r =>
            {
                var country = Country("身分證明", r[3], tables.Findings);
                return new Document(BankDocumentTypeOfProfileId(r[1], country), r[2], country);
            })
            .ToList();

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

    private static List<string> CountriesOfKind(List<string[]> countries, string kind, List<string> findings) =>
        countries.Where(r => r[1] == kind).Select(r => Country(kind, r[2], findings)).OfType<string>().ToList();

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

    // No '(' inside the URL: a run of "(http://a" no longer rescans to the end from every '(' (quadratic in the cell).
    [GeneratedRegex("\\((https?://[^()\\s]+)\\)")]
    private static partial Regex SourceUrl();

    private const int MaxProviderLine = 60;

    private static bool IsProviderLine(string line) =>
        line.Length is > 0 and <= MaxProviderLine && line.Any(char.IsLetter) && !line.Any(CjkText.IsCjk);

    // The media header: id, section, headline, author, word count, then the date line (the sixth line); two spare lines
    // for a headline or section that wraps. Past it the text is body.
    private const int MediaHeaderLines = 8;

    private static NewsItem ReadNews(string profileId, string[] rawLines)
    {
        var lines = rawLines.Select(l => l.Trim()).ToArray();
        // The media date line is read in the header block only, so a body line that is just a date never becomes the
        // header date; the court shape only when that block has none, so a "公告日：…" line in an article's body cannot flip it.
        var dateIndex = Array.FindIndex(lines, 0, Math.Min(lines.Length, MediaHeaderLines), l => NewsDate().IsMatch(l));
        return (dateIndex < 0 ? ReadCourtRelease(profileId, lines) : null) ?? ReadArticle(profileId, lines, dateIndex);
    }

    // Media article: id line, section, headline, author, "522 字", "2017 年 5 月 9 日" (or "2017年5月9日"), publication,
    // then optionally a source code (only when a language line follows it), a language and a copyright line; the body; the
    // provider line, "文件 <id>" and a UI version line. The text the readers see is the headline and the body.
    private static NewsItem ReadArticle(string profileId, string[] lines, int dateIndex)
    {
        // The document line is the trailer only in trailer position: the last such line, followed by nothing but blank
        // lines and the UI version line. A body line such as "文件 A123" stays body.
        var docIndex = Array.FindLastIndex(lines, l => NewsDocument().IsMatch(l));
        if (docIndex >= 0 && lines[(docIndex + 1)..].Any(l => l.Length > 0 && !VersionLine().IsMatch(l))) docIndex = -1;
        var title = lines.ElementAtOrDefault(2) ?? "";
        var docId = docIndex >= 0 ? NewsDocument().Match(lines[docIndex]).Groups[1].Value : null;
        if (dateIndex < 0) return new NewsItem(profileId, docId, title, null, null, string.Join('\n', lines));

        // Through the date parser, which half-widths full-width digits and refuses 13月 or 2月30日: an impossible date is no date.
        var g = NewsDate().Match(lines[dateIndex]).Groups;
        var published = PartialDate.Parse($"{g[1].Value}/{g[2].Value}/{g[3].Value}");
        var start = Math.Min(dateIndex + 2, lines.Length); // a file cut after its date line has no body
        bool At(int i, Regex r) => i < lines.Length && r.IsMatch(lines[i]);
        if (At(start, SourceCodeLine()) && At(start + 1, LanguageLine())) start++; // the source code is known by its place
        if (At(start, LanguageLine())) start++;
        if (At(start, CopyrightLine())) start++;
        // In the full trailer (provider, 文件 <id>, UI <version>) the provider line stands before 文件: a short line without a
        // CJK character after a Chinese body. Without the version line, or when that line is CJK text or the body is not
        // Chinese (an English body's last line cannot be told from a company name), it is body.
        var fullTrailer = docIndex > start && At(docIndex + 1, VersionLine()) && IsProviderLine(lines[docIndex - 1])
            && lines[start..(docIndex - 1)].Any(l => l.Any(CjkText.IsCjk));
        var end = docIndex >= start ? Math.Max(start, fullTrailer ? docIndex - 1 : docIndex) : lines.Length;
        while (end > start && (lines[end - 1].Length == 0 || VersionLine().IsMatch(lines[end - 1]))) end--;
        return new NewsItem(profileId, docId, title, lines.ElementAtOrDefault(dateIndex + 1), published, Body(title, lines[start..end]));
    }

    // Court press release: "公 告 日：106.05.09" (a dotted 民國 date; share-link text may follow), "發布單位：<court>",
    // "標 題：<title>", "檔案下載：" and the file name; then the body. The header is the leading block only: a label after
    // the body is body. Null when that block has no dated 公告日 label.
    private static NewsItem? ReadCourtRelease(string profileId, string[] lines)
    {
        var headerEnd = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            var header = l.Length == 0 || l.StartsWith("名單資料編號", StringComparison.Ordinal) || ReleaseDateLabel().IsMatch(l)
                || ReleaseUnit().IsMatch(l) || ReleaseTitle().IsMatch(l) || ReleaseDownload().IsMatch(l)
                || (i > 0 && ReleaseDownload().IsMatch(lines[i - 1]) && AttachmentName().IsMatch(l));
            if (!header) break;
            headerEnd = i;
        }
        var head = lines[..(headerEnd + 1)];
        var dateIndex = Array.FindIndex(head, l => ReleaseDate().IsMatch(l));
        if (dateIndex < 0) return null;
        string? Labelled(Regex label) =>
            head.FirstOrDefault(label.IsMatch) is { } l ? SourceValues.NullIfPlaceholder(label.Match(l).Groups["v"].Value.Trim()) : null;
        var title = Labelled(ReleaseTitle()) ?? "";
        return new NewsItem(profileId, null, title, Labelled(ReleaseUnit()), ReleaseDateOf(ReleaseDate().Match(head[dateIndex])), Body(title, lines[(headerEnd + 1)..]));
    }

    // A dotted three-part date is read as 民國 only here, after the 公告日 label; a four-digit year is a Gregorian one.
    private static PartialDate? ReleaseDateOf(Match m)
    {
        var (y, mo, d) = (m.Groups["y"].Value, m.Groups["m"].Value, m.Groups["d"].Value);
        return PartialDate.Parse(y.Length == 4 ? $"{y}/{mo}/{d}" : $"民國{y}年{mo}月{d}日");
    }

    private static string Body(string title, string[] body) =>
        string.Join('\n', new[] { title }.Concat(body).Where(l => l.Length > 0));

    [GeneratedRegex("^(\\d{4})\\s*年\\s*(\\d{1,2})\\s*月\\s*(\\d{1,2})\\s*日$")]
    private static partial Regex NewsDate();

    [GeneratedRegex("^文件 (\\S+)$")]
    private static partial Regex NewsDocument();

    // After the publication: a source code (SMPL), a language (中文(繁體)) and a copyright line, in that order.
    [GeneratedRegex("^[A-Z][A-Z0-9]{1,11}$")]
    private static partial Regex SourceCodeLine();

    [GeneratedRegex("^(?:中文|英文|日文|English|Chinese|Japanese)\\s*(?:[(（][^)）]*[)）])?$")]
    private static partial Regex LanguageLine();

    [GeneratedRegex("^(?:\\([cC]\\)|（[cC]）|©|Copyright\\b).*$")]
    private static partial Regex CopyrightLine();

    [GeneratedRegex("^公\\s*告\\s*日\\s*[:：]")]
    private static partial Regex ReleaseDateLabel();

    [GeneratedRegex("^UI\\s+[\\d.]+$")]
    private static partial Regex VersionLine();

    [GeneratedRegex("^公\\s*告\\s*日\\s*[:：]\\s*(?<y>\\d{2,4})\\.(?<m>\\d{1,2})\\.(?<d>\\d{1,2})(?!\\d)")]
    private static partial Regex ReleaseDate();

    [GeneratedRegex("^發\\s*布\\s*單\\s*位\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseUnit();

    [GeneratedRegex("^標\\s*題\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseTitle();

    [GeneratedRegex("^檔\\s*案\\s*下\\s*載\\s*[:：](?<v>.*)$")]
    private static partial Regex ReleaseDownload();

    [GeneratedRegex("^\\S+\\.(?:pdf|docx?|odt|txt|html?)$", RegexOptions.IgnoreCase)]
    private static partial Regex AttachmentName();

    // "Profile_ID: 1", "性別:\tMale", "類別:"; excludes free text such as "Watchlist ProfileNotes: ..." (key has a space).
    [GeneratedRegex("^([^\\s:：]+\\??)[:：]\\s*(.*)$")]
    private static partial Regex KeyLine();
}
