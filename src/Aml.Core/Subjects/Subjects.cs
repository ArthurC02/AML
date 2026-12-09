using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.Shared;

namespace Aml.Core.Subjects;

public enum SubjectRole { Customer, RelatedParty }

public sealed record Address(string Role, string Raw, string? Normalized, string? Country, ValueState State = ValueState.Present, string? Detail = null)
{
    /// <summary>The block's country field contradicts the address text (FIELD_CONFLICT).</summary>
    public bool Conflict { get; init; }
}

public sealed record Document(
    [property: Description("證件類型，例如 TW_NATIONAL_ID、PASSPORT")] string? Type,
    [property: Description("證件號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number,
    [property: Description("發證國（ISO 3166-1 alpha-2）")] string? IssuingCountry = null)
{
    private const string TaiwanTypePrefix = "TW_";
    private const string Taiwan = "TW";

    // Export readers store the resolved ISO code or nothing; a record built directly may still hold raw text, read as a
    // typed value read strictly (SourceValues.IdentifierCountry: an exact upper-case alpha-2 code is that country; [TW] with
    // text naming no country is none).
    // An ambiguous issuing country is kept through a JSON round trip, so a TW_ type never implies Taiwan for it.
    [Description("發證國無法明確判讀（AMBIGUOUS）；此時不由證件類型推定 TW")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IssuingCountryAmbiguous { get; init; }

    /// <summary>
    /// The label the source gave a registration number (證件種類, the Profile's 身分證明 type, or the customer's tax field
    /// 稅號/統一編號); only a uniform-number label lets a Taiwan number conclude (identity-adjudication.md#direct-entity-identifier-match).
    /// </summary>
    [Description("登記號碼在來源所載的證件種類原文（例如 統一編號、Registration Number）；台灣登記號碼須標為統一編號才可直接判定")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeAsWritten { get; init; }

    [property: Description("發證國；台灣證件類型隱含 TW")]
    public string? Country => IssuingCountry ?? CountryFromType;

    internal string? ComparedCountry() => IssuingCountryAmbiguous ? null
        : IssuingCountry is { } raw && (Countries.IsAlpha2(raw.Trim()) || SourceValues.NullIfPlaceholder(raw) is not null)
            ? SourceValues.IdentifierCountry(raw) : CountryFromType;

    private string? CountryFromType =>
        Type?.TrimStart().StartsWith(TaiwanTypePrefix, StringComparison.OrdinalIgnoreCase) == true ? Taiwan : null;

    /// <summary>What <see cref="Type"/> is (<see cref="Normalization.DocumentType.Of"/>).</summary>
    internal DocumentType DocumentType => DocumentType.Of(Type);

    /// <summary>The country in its key: none for an IMO number, which identifies a vessel whatever its flag; the compared country otherwise.</summary>
    internal string? KeyCountry() => DocumentType.IsImo ? null : ComparedCountry();

    /// <summary>
    /// Its comparable number (<see cref="DocumentNumbers.ComparableKey"/>): null without a type, for an entity's type when
    /// compared for a <paramref name="person"/>, and without a compared country unless it is an IMO number.
    /// </summary>
    internal string? ComparableNumber(bool person) =>
        DocumentType is not { IsNone: false } type || person && type.IsEntity || !type.IsImo && ComparedCountry() is null
            ? null : DocumentNumbers.ComparableKey(Number, type.Code);

    /// <summary>
    /// One string two documents share exactly when <see cref="SameKind"/> holds and their <see cref="ComparableNumber"/>s
    /// are equal: type, <see cref="KeyCountry"/> and number; null when the document gives no comparable number. Profile
    /// merging and the index's document route post Profiles by it.
    /// </summary>
    internal string? DocumentKey() =>
        ComparableNumber(person: false) is { } number ? $"{DocumentType.Code}|{KeyCountry()}|{number}" : null;

    /// <summary>The same type and, unless an IMO number, a known and equal compared country; never an entity's type for a <paramref name="person"/>.</summary>
    internal bool SameKind(Document other, bool person) =>
        DocumentType is { IsNone: false } type && type == other.DocumentType && !(person && type.IsEntity)
        && (type.IsImo || ComparedCountry() is { } country && country == other.ComparedCountry());

    /// <summary>The same kind (<see cref="SameKind"/>) and a comparable number on both: only then do two documents say something about identity.</summary>
    internal bool IsComparableWith(Document other, bool person) =>
        SameKind(other, person) && ComparableNumber(person) is not null && other.ComparableNumber(person) is not null;
}

public sealed record Employment(string Organization, string? Title, PartialDate? From, PartialDate? To);

public sealed record Relative(string Name, string Relation, bool IsEntity = false);

// Only this customer's or related party's own data is compared with a Profile.
public sealed partial record ScreenedSubject(
    SubjectRole Role,
    string? Relationship,
    IReadOnlyList<string> Names,
    Gender? Gender,
    PartialDate? DateOfBirth,
    IReadOnlyList<string> Nationalities,
    Document? Document,
    string? ReferenceNumber,
    FieldValue? TaxId,
    string? Occupation,
    IReadOnlyList<Address> Addresses,
    IReadOnlyList<string> Findings,
    IReadOnlyList<Employment>? Employments = null,
    IReadOnlyList<Relative>? Relatives = null,
    string? PartyType = null)
{
    /// <summary>A legal person or group (客戶類型 法人): compared on entity identifiers, never on DOB or nationality rules.</summary>
    public bool IsEntity => IsEntityType(PartyType);

    /// <summary>
    /// The subject is itself a ship: its party type is one of <see cref="SourceProfile.VesselTypes"/> (船舶, Vessel, Ship;
    /// trimmed, full width folded, any case). The bank's customer export writes 個人 or 法人 today, so no customer is
    /// known to be a ship until it writes one of these (an open question).
    /// </summary>
    internal bool IsVessel => PartyType is { } t && SourceProfile.VesselTypes.Contains(TextFolding.Nfkc(t).Trim());

    /// <summary>The bank's alias of the customer (客戶別名), as written; also in <see cref="Names"/>, so it is a name form compared like the others.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>The customer's position or title (職位, 職稱); shown, never compared.</summary>
    public string? Title { get; init; }

    /// <summary>The customer's birth place (出生地點); read, never compared.</summary>
    public string? BirthPlace { get; init; }

    /// <summary>The customer's account-opening date (開戶日期); only ordered against the Profile's date of death (DEATH_BEFORE_ACCOUNT_OPENING).</summary>
    public PartialDate? AccountOpenedOn { get; init; }

    /// <summary>
    /// A party (the customer, a related party, a relative) is a legal person or group: it has a party type and that type is
    /// not a natural person's (<see cref="IsNaturalPersonType"/>). The one reading for every party; no type is a person.
    /// </summary>
    public static bool IsEntityType(string? partyType) => partyType is { } t && !IsNaturalPersonType(t);

    /// <summary>
    /// A natural person's type, read by a closed vocabulary since no list of legal-person words is complete: blank, or the
    /// value holds a natural-person word and nothing but those and the allowed words around them
    /// (<see cref="TypeWords.HoldsNaturalPerson"/>, the one reading a list record's type shares). Anything else (非 alone, 法人,
    /// 工作室, Corporation, Non, a digit, a symbol, an unknown word) makes it a legal person or group: reading a legal person as
    /// a natural one is the costly error, the other costs a REVIEW.
    /// </summary>
    public static bool IsNaturalPersonType(string partyType) =>
        string.IsNullOrWhiteSpace(partyType) || TypeWords.HoldsNaturalPerson(partyType);

    /// <summary>
    /// The subject is affirmatively a legal person (<see cref="IsLegalPersonType"/>): only such a subject concludes on an equal
    /// registration number. A party type that is neither this nor a natural person's still takes the entity decision, which
    /// then concludes nothing on a registration number.
    /// </summary>
    public bool IsLegalPerson => PartyType is { } t && IsLegalPersonType(t);

    /// <summary>
    /// A legal person's type, read by a closed vocabulary the way <see cref="IsNaturalPersonType"/> reads a natural person's
    /// (NFKC, lower case, the same separators): every word is a legal-person word (<see cref="LegalCjkWords"/>,
    /// <see cref="LegalLatinPhrases"/>) or an allowed word around it (<see cref="TypeWords.AllowedCjkWords"/>,
    /// <see cref="LegalAllowedLatinWords"/>, non only before resident), and at least one is a legal-person word. A
    /// natural-person word outside a legal-person phrase (Natural Person (sole proprietor), 個人獨資), a blank, or any other
    /// word makes it none.
    /// </summary>
    public static bool IsLegalPersonType(string partyType)
    {
        var legal = false;
        var tokens = TypeWords.Tokens(partyType);
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (char.IsAsciiLetter(t[0]))
            {
                var at = i;
                if (LegalLatinPhrases.FirstOrDefault(p => tokens.Skip(at).Take(p.Length).SequenceEqual(p)) is { } phrase)
                {
                    legal = true;
                    i += phrase.Length - 1;
                }
                else if (!LegalAllowedLatinWords.Contains(t) && !(t == "non" && i + 1 < tokens.Count && tokens[i + 1] == "resident")) return false;
            }
            else if (TypeWords.CjkWords(t, LegalCjkWords) is { } holdsLegal) legal |= holdsLegal;
            else return false;
        }
        return legal;
    }

    /// <summary>
    /// A party's document is a <c>REGISTRATION_NUMBER</c>: its label is a registration label
    /// (<see cref="DocumentNumbers.IsRegistrationLabel"/>) and the party is affirmatively a legal person
    /// (<see cref="IsLegalPersonType"/>). A sole proprietor's business number never identifies a natural person, and a party
    /// type that is neither says nothing, so for them the label stays a type kept as written.
    /// </summary>
    public static bool IsRegistrationNumber(string? partyType, string? documentLabel) =>
        partyType is { } t && IsLegalPersonType(t) && DocumentNumbers.IsRegistrationLabel(documentLabel);

    // The legal-person vocabulary (the briefing session's, from a second-family review): the export's 法人 and the common
    // wordings of a company or organisation; longer phrases first.
    private static readonly string[] LegalCjkWords =
        ["法人", "財團法人", "社團法人", "公司", "企業", "企业", "機構", "机构", "團體", "团体", "組織", "组织", "非自然人", "非個人", "非个人"];
    private static readonly string[][] LegalLatinPhrases =
    [
        ["non", "natural", "person"], ["legal", "person"], ["legal", "entity"], ["non", "individual"],
        ["company"], ["corporate"], ["corporation"], ["entity"], ["organisation"], ["organization"],
    ];
    private static readonly HashSet<string> LegalAllowedLatinWords =
        ["private", "public", "domestic", "foreign", "local", "resident", "customer", "client", "account", "kyc", "a", "an", "the"];
}

/// <summary>
/// How a type value is read against a closed vocabulary of words, and the one natural-person word list: "a natural person's
/// type" has one reading and one list, shared by a party's type (<see cref="ScreenedSubject.IsNaturalPersonType"/>) and a
/// list record's type (<see cref="SourceProfile.IsPersonRecord"/>), which neither owns. A vocabulary of its own is split off
/// when a real difference between the two appears. The legal-person reading (<see cref="ScreenedSubject.IsLegalPersonType"/>)
/// keeps its own words and shares the tokens and the allowed CJK words.
/// </summary>
internal static partial class TypeWords
{
    private static readonly string[] NaturalCjkWords = ["個人", "个人", "自然人"];
    private static readonly HashSet<string> NaturalLatinWords = ["person", "individual"];
    private static readonly HashSet<string> AllowedLatinWords =
        ["natural", "private", "personal", "retail", "domestic", "foreign", "local", "resident", "customer", "client", "account", "sole", "kyc", "a", "an", "the"];

    /// <summary>The CJK words allowed around a natural-person or legal-person word.</summary>
    internal static readonly string[] AllowedCjkWords =
        ["本國", "本国", "外國", "外国", "境內", "境内", "境外", "國內", "国内", "國外", "国外", "居民", "非居民", "外籍", "本籍", "本行", "居住", "高資產",
        "一般", "戶", "户", "客戶", "客户", "帳戶", "账户"];

    /// <summary>
    /// After NFKC (full width to half width) and lower case, with the separators of <see cref="Separators"/>, the value holds
    /// a natural-person word and nothing but those and the allowed words around them (non only before resident). A blank
    /// value holds none.
    /// </summary>
    internal static bool HoldsNaturalPerson(string value)
    {
        var natural = false;
        var tokens = Tokens(value);
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (char.IsAsciiLetter(t[0]))
            {
                if (NaturalLatinWords.Contains(t)) natural = true;
                // non only as non-resident: Non-individual, Non Person are no natural person.
                else if (!AllowedLatinWords.Contains(t) && !(t == "non" && i + 1 < tokens.Count && tokens[i + 1] == "resident")) return false;
            }
            else if (CjkWords(t, NaturalCjkWords) is { } holdsNatural) natural |= holdsNatural;
            else return false;
        }
        return natural;
    }

    /// <summary>The value's words: NFKC, lower case, split at <see cref="Separators"/>, then into runs of ASCII letters and of anything else.</summary>
    internal static List<string> Tokens(string value) =>
        [.. Separators().Split(TextFolding.Nfkc(value).ToLowerInvariant()).SelectMany(piece => LatinOrOther().Matches(piece).Select(m => m.Value))];

    /// <summary>A run of CJK text split wholly into marked and allowed words (<see cref="AllowedCjkWords"/>): null when it cannot be; else whether one is a marked word.</summary>
    internal static bool? CjkWords(string run, string[] marked)
    {
        // best[i]: the text from i splits wholly (null if not), and whether a marked word is among the words.
        var best = new bool?[run.Length + 1];
        best[run.Length] = false;
        for (var i = run.Length - 1; i >= 0; i--)
            foreach (var w in marked.Concat(AllowedCjkWords))
                if (i + w.Length <= run.Length && string.CompareOrdinal(run, i, w, 0, w.Length) == 0 && best[i + w.Length] is { } rest)
                    best[i] = (best[i] ?? false) || rest || marked.Contains(w);
        return best[0];
    }

    // The only separators: whitespace, brackets, commas, slashes, colons, full stops and hyphens. Any other character (a
    // symbol such as ¬ or ≠) must be part of an allowed word, so it makes the value no natural person.
    [GeneratedRegex(@"[\s()（）\[\]【】,，、/／:：.\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

    // A run of ASCII letters, or a run of anything else (CJK, digits, symbols), within one separated piece.
    [GeneratedRegex(@"[a-z]+|[^a-z]+", RegexOptions.CultureInvariant)]
    private static partial Regex LatinOrOther();
}

public sealed record SourceCategory([property: Description("名單類別")] string Category, [property: Description("名單子類別")] string? Subcategory);

public sealed record ProfileRole(
    [property: Description("職稱")] string Title,
    [property: Description("機構")] string Organization,
    [property: Description("起始日期")] PartialDate? From,
    [property: Description("結束日期")] PartialDate? To = null);

public sealed record ProfileRelationship(
    [property: Description("關係人的名單編號")] string ProfileId,
    [property: Description("關係人姓名或名稱")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("關係，依來源原文")] string Relation,
    [property: Description("是否為公司或組織")] bool IsEntity = false)
{
    internal bool IsEmployer() => Relation.Equals("Employer", StringComparison.OrdinalIgnoreCase);
}

public sealed record OtherIdentifier([property: Description("識別碼名稱")] string Label, [property: Description("號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number);

public sealed record OfficialListEntry(
    [property: Description("發布機關")] string Authority,
    [property: Description("名單名稱")] string List,
    [property: Description("狀態")] string Status,
    [property: Description("罪名")] string? Offence);

public sealed record SourceProfile(
    [property: Description("名單鍵（DJ:<名單編號>）")] string ProfileKey,
    [property: Description("性別")] Gender? Gender,
    [property: Description("姓名與別名")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> Names,
    [property: Description("出生日期（可能只有年或年月）")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<PartialDate> DatesOfBirth,
    [property: Description("國籍（ISO 3166-1 alpha-2）")] IReadOnlyList<string> Citizenship,
    [property: Description("地址國家")] IReadOnlyList<string> AddressCountries,
    [property: Description("名單類別")] IReadOnlyList<SourceCategory> Categories,
    [property: Description("關鍵字")] IReadOnlyList<string> Keywords,
    [property: Description("職務")] IReadOnlyList<ProfileRole> Roles,
    [property: Description("關係人")] IReadOnlyList<ProfileRelationship> Relationships,
    [property: Description("官方名單記錄")] OfficialListEntry? OfficialList,
    [property: Description("資料品質 finding")] IReadOnlyList<string> Findings,
    [property: Description("名單引用的來源")] IReadOnlyList<SourceReference> Sources,
    [property: Description("身分證件")] IReadOnlyList<Document>? Documents = null,
    [property: Description("地址")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string>? AddressLines = null,
    [property: Description("死亡日期")][property: Sensitivity(Sensitivity.Personal)] PartialDate? DateOfDeath = null,
    [property: Description("記錄類型：Person 或組織、船舶等")] string RecordType = "Person",
    [property: Description("非證件的識別碼")] IReadOnlyList<OtherIdentifier>? OtherIdentifiers = null,
    [property: Description("指控相關國家")] IReadOnlyList<string>? AllegationCountries = null,
    [property: Description("居住國家（Resident of）；不是國籍，不參與比對")] IReadOnlyList<string>? ResidenceCountries = null,
    [property: Description("名單記載是否已故（已故?）；未記載或無法讀取時為 null")] bool? Deceased = null,
    [property: Description("名單的英文附註（Watchlist ProfileNotes），依原文保存並依標籤分段；只讀其中名單人物事件的日期，作身分的年齡提示（AGE_IMPLAUSIBLE_AT_DOCUMENT，不自動判定），以及為名單人物所載的出生日期，作覆核提示（NOTES_BIRTH_DATE_CONFLICT，相差逾 2 年時提示並阻止證件直接相符，不自動判定）；其餘不參與判斷。沒有附註時為 null")] ProfileNotes? Notes = null)
{
    [JsonIgnore]
    public IReadOnlyList<PartialDate>? DeathDateCandidates { get; init; }

    /// <summary>
    /// The record is a natural person: its type is read by the one reading of a natural person's type, shared with the party
    /// type (<see cref="TypeWords.HoldsNaturalPerson"/>: Person, Individual, Natural Person, 自然人, 個人, Individual Customer,
    /// 個人戶 …). A blank or empty type is not: a record type left empty says nothing, and the reader writes Person only when
    /// the field is absent. Identity compares persons only against such a record; any other record type takes the entity
    /// decision, where a type that is neither an organisation nor a vessel concludes nothing.
    /// </summary>
    internal bool IsPersonRecord => !string.IsNullOrWhiteSpace(RecordType) && TypeWords.HoldsNaturalPerson(RecordType);

    // The kinds that name a ship, for a record type and a subject's party type alike (trimmed, any case): an IMO number
    // identifies a ship, so it concludes only between two of them (identity-adjudication.md#direct-entity-identifier-match).
    internal static readonly HashSet<string> VesselTypes = new(StringComparer.OrdinalIgnoreCase) { "Vessel", "Ship", "船舶" };

    /// <summary>The record is a ship (<see cref="VesselTypes"/>): only such a record concludes on an equal IMO number.</summary>
    internal bool IsVesselRecord => VesselTypes.Contains(FoldedRecordType);

    // The record type folded as the subject's party type is: NFKC (full width to half width), then trimmed.
    private string FoldedRecordType => TextFolding.Nfkc(RecordType).Trim();

    // The record types the list readers write for a company or other organisation (the vendor's 記錄類型, a page firm's Entity);
    // a vessel, aircraft or other non-person record is none of them.
    private static readonly HashSet<string> OrganisationRecordTypes = new(StringComparer.OrdinalIgnoreCase) { "Entity", "Organization", "Organisation", "Company" };

    /// <summary>The record is an organisation (<see cref="OrganisationRecordTypes"/>): only such a record concludes on an equal registration number.</summary>
    internal bool IsOrganisationRecord => OrganisationRecordTypes.Contains(FoldedRecordType);

    /// <summary>The names of this record and <paramref name="subject"/> are compared as organisations' (a subject that is not a
    /// natural person against an organisation record, a list vendor's or a firm a page names;
    /// identity-adjudication.md#organisation-name-comparison); every other pair, a vessel record's included, by the person-name comparison.</summary>
    internal bool ComparesNamesAsOrganisation(ScreenedSubject subject) => subject.IsEntity && IsOrganisationRecord;
}

public sealed record ProfileNotes(
    [property: Description("附註原文")][property: Sensitivity(Sensitivity.Personal)] string Raw,
    [property: Description("在名單檔中的位置（名單資料_<編號>.txt:<行>）")] string Location,
    [property: Description("依原文標籤分出的段落，依原文順序")] IReadOnlyList<ProfileNotePart> Parts)
{
    /// <summary>
    /// The most characters of compacted notes kept and read, a workbook cell's limit: the reader cuts longer notes here
    /// (FIELD_TRUNCATED:ProfileNotes), and the notes reading reads none longer (NotesEvents.Read), which bounds its cost.
    /// </summary>
    public const int MaxCharacters = 32_767;
}

public sealed record ProfileNotePart(
    [property: Description("原文標籤，例如 Last Reviewed Date、Keywords、People mentioned、Companies mentioned、Profile；第一個標籤前的文字為 null")] string? Label,
    [property: Description("該段原文")][property: Sensitivity(Sensitivity.Personal)] string Text);

public sealed record SourceReference(
    [property: Description("來源編號")] string Id,
    [property: Description("來源名稱")] string Name,
    [property: Description("網址")] string? Url,
    [property: Description("發布日期（ISO，依來源精度）")] string? PublishedOn,
    [property: Description("取得日期（ISO）")] string? RetrievedOn);

/// <param name="Url">A received page's URL; null for news attached in the export.</param>
/// <param name="RetrievedOn">When a received page was fetched (ISO date); null for news attached in the export.</param>
/// <param name="UpdatedOn">A received page's update date when it states no publication date: shown, never a report date (PublishedOn is then null).</param>
public sealed record NewsItem(string ProfileId, string? DocumentId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null)
{
    /// <summary>
    /// The item's source id, the one the explanation lists and text-read evidence names (<see cref="Shared.Evidence.Sources"/>):
    /// its document id (a received page's id), else &lt;key&gt;#news for the first item of the Profile and &lt;key&gt;#news-&lt;n&gt; for the n-th.
    /// Never blank: an empty or white-space document id is no id.
    /// </summary>
    public string SourceId(string profileKey, int index) =>
        !string.IsNullOrWhiteSpace(DocumentId) ? DocumentId : index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";

    /// <summary>The source id of a Profile's notes, which are part of the record itself.</summary>
    public static string NotesSourceId(string profileKey) => $"{profileKey}#notes";

    /// <summary>Each item's <see cref="SourceId"/>, in order.</summary>
    public static IReadOnlyList<string> SourceIds(string profileKey, IReadOnlyList<NewsItem> news) => [.. news.Select((n, i) => n.SourceId(profileKey, i))];
}

// Is RCA? is kept as read, so a NO can be told from a blank, but it is not one of the three list flags.
public sealed record ListFlags(FlagValue Pep, FlagValue Blacklist, FlagValue AdverseNews, FlagValue Rca = FlagValue.Missing)
{
    public static readonly ListFlags None = new(FlagValue.Missing, FlagValue.Missing, FlagValue.Missing);

    public bool AllMissing => Pep == FlagValue.Missing && Blacklist == FlagValue.Missing && AdverseNews == FlagValue.Missing;

    public static ListFlags Merge(IEnumerable<ListFlags> rows)
    {
        var list = rows.ToList();
        return new(Strongest(list.Select(f => f.Pep)), Strongest(list.Select(f => f.Blacklist)), Strongest(list.Select(f => f.AdverseNews)), Strongest(list.Select(f => f.Rca)));
    }

    private static FlagValue Strongest(IEnumerable<FlagValue> v) =>
        v.Contains(FlagValue.Yes) ? FlagValue.Yes : v.Contains(FlagValue.Unparseable) ? FlagValue.Unparseable
        : v.Contains(FlagValue.No) ? FlagValue.No : FlagValue.Missing;
}

// Legacy columns become an ImportedDecision only, never evidence.
/// <param name="LegacyDecision">The row's 是否符合名單？ cells as written (joined with " | " when both sub-columns hold a value).</param>
public sealed record CandidateRow(string MatchedName, string ProfileId, string? LegacyReason, bool IsRca, ListFlags? Flags = null, string? LegacyDecision = null);

public sealed record ImportedDecision(
    [property: Description("來源欄位")] string Field,
    [property: Description("原文內容")][property: Sensitivity(Sensitivity.Personal)] string Value,
    [property: Description("是否經獨立驗證；舊決定永遠不是系統判斷")] bool IndependentlyVerified = false,
    [property: Description("疑似名單表中此列的名單編號；整案的舊決定為 null")] string? ProfileId = null);
