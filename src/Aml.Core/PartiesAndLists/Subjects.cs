using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists;

public enum SubjectRole { Customer, RelatedParty }

public sealed record Address(string Role, string Raw, string? Normalized, string? Country, ValueState State = ValueState.Present, string? Detail = null)
{
    public bool Conflict { get; init; }
}

public sealed record Document(
    [property: Description("證件類型，例如 TW_NATIONAL_ID、PASSPORT")] string? Type,
    [property: Description("證件號碼")][property: Sensitivity(Sensitivity.Identifier)] string Number,
    [property: Description("發證國（ISO 3166-1 alpha-2）")] string? IssuingCountry = null)
{
    private const string TaiwanTypePrefix = "TW_";
    private const string Taiwan = "TW";

    // Kept through a JSON round trip, so a TW_ type never implies Taiwan for an ambiguous issuing country.
    [Description("發證國無法明確判讀（AMBIGUOUS）；此時不由證件類型推定 TW")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IssuingCountryAmbiguous { get; init; }

    [Description("登記號碼在來源所載的證件種類原文（例如 統一編號、Registration Number）；台灣登記號碼須標為統一編號才可直接判定")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeAsWritten { get; init; }

    [property: Description("發證國；台灣證件類型隱含 TW")]
    public string? Country => IssuingCountry ?? CountryFromType;

    // A record built directly may still hold raw text, read strictly (SourceValues.IdentifierCountry).
    internal string? ComparedCountry() => IssuingCountryAmbiguous ? null
        : IssuingCountry is { } raw && (Countries.IsAlpha2(raw.Trim()) || SourceValues.NullIfPlaceholder(raw) is not null)
            ? SourceValues.IdentifierCountry(raw) : CountryFromType;

    private string? CountryFromType =>
        Type?.TrimStart().StartsWith(TaiwanTypePrefix, StringComparison.OrdinalIgnoreCase) == true ? Taiwan : null;

    internal DocumentType DocumentType => DocumentType.Of(Type);

    /// <summary>None for an IMO number, which identifies a vessel whatever its flag.</summary>
    internal string? KeyCountry() => DocumentType.IsImo ? null : ComparedCountry();

    internal string? ComparableNumber(bool person) =>
        DocumentType is not { IsNone: false } type || person && type.IsEntity || !type.IsImo && ComparedCountry() is null
            ? null : DocumentNumbers.ComparableKey(Number, type.Code);

    /// <summary>Equal exactly when <see cref="SameKind"/> holds and the comparable numbers are equal; Profile merging and the index post by it.</summary>
    internal string? DocumentKey() =>
        ComparableNumber(person: false) is { } number ? $"{DocumentType.Code}|{KeyCountry()}|{number}" : null;

    internal bool SameKind(Document other, bool person) =>
        DocumentType is { IsNone: false } type && type == other.DocumentType && !(person && type.IsEntity)
        && (type.IsImo || ComparedCountry() is { } country && country == other.ComparedCountry());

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
    public bool IsEntity => IsEntityType(PartyType);

    /// <summary>The bank's customer export writes only 個人 or 法人 today, so no customer is yet known to be a ship (an open question).</summary>
    internal bool IsVessel => PartyType is { } t && SourceProfile.VesselTypes.Contains(TextFolding.Nfkc(t).Trim());

    /// <summary>Also in <see cref="Names"/>, so compared like the other name forms.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Shown, never compared.</summary>
    public string? Title { get; init; }

    /// <summary>Read, never compared.</summary>
    public string? BirthPlace { get; init; }

    /// <summary>Only ordered against the Profile's date of death (DEATH_BEFORE_ACCOUNT_OPENING).</summary>
    public PartialDate? AccountOpenedOn { get; init; }

    public static bool IsEntityType(string? partyType) => partyType is { } t && !IsNaturalPersonType(t);

    /// <summary>Anything unknown makes a legal person: reading a legal person as a natural one is the costly error.</summary>
    public static bool IsNaturalPersonType(string partyType) =>
        string.IsNullOrWhiteSpace(partyType) || TypeWords.HoldsNaturalPerson(partyType);

    /// <summary>A type that is neither this nor a natural person's still takes the entity decision, but concludes nothing on a registration number.</summary>
    public bool IsLegalPerson => PartyType is { } t && IsLegalPersonType(t);

    /// <summary>A natural-person word outside a legal-person phrase (個人獨資) makes it none.</summary>
    public static bool IsLegalPersonType(string partyType) => TypeWords.Holds(TypeWords.Tokens(partyType), LegalWord);

    private static TypeWords.Word? LegalWord(List<string> tokens, int i)
    {
        var t = tokens[i];
        if (!char.IsAsciiLetter(t[0])) return TypeWords.CjkWords(t, LegalCjkWords) is { } marks ? new(marks, 1) : null;
        if (LegalLatinPhrases.FirstOrDefault(p => tokens.Skip(i).Take(p.Length).SequenceEqual(p)) is { } phrase) return new(true, phrase.Length);
        return LegalAllowedLatinWords.Contains(t) || TypeWords.IsNonResident(tokens, i) ? new(false, 1) : null;
    }

    /// <summary>A sole proprietor's business number never identifies a natural person.</summary>
    public static bool IsRegistrationNumber(string? partyType, string? documentLabel) =>
        partyType is { } t && IsLegalPersonType(t) && DocumentNumbers.IsRegistrationLabel(documentLabel);

    private static readonly string[] LegalCjkWords =
        ["法人", "財團法人", "社團法人", "公司", "企業", "企业", "機構", "机构", "團體", "团体", "組織", "组织", "非自然人", "非個人", "非个人"];
    // Longer phrases first: the first that matches is taken.
    private static readonly string[][] LegalLatinPhrases =
    [
        ["non", "natural", "person"], ["legal", "person"], ["legal", "entity"], ["non", "individual"],
        ["company"], ["corporate"], ["corporation"], ["entity"], ["organisation"], ["organization"],
    ];
    private static readonly HashSet<string> LegalAllowedLatinWords =
        ["private", "public", "domestic", "foreign", "local", "resident", "customer", "client", "account", "kyc", "a", "an", "the"];
}

/// <summary>Shared by a party's type and a list record's type; split it only when a real difference appears.</summary>
internal static partial class TypeWords
{
    private static readonly string[] NaturalCjkWords = ["個人", "个人", "自然人"];
    private static readonly HashSet<string> NaturalLatinWords = ["person", "individual"];
    private static readonly HashSet<string> AllowedLatinWords =
        ["natural", "private", "personal", "retail", "domestic", "foreign", "local", "resident", "customer", "client", "account", "sole", "kyc", "a", "an", "the"];

    internal static readonly string[] AllowedCjkWords =
        ["本國", "本国", "外國", "外国", "境內", "境内", "境外", "國內", "国内", "國外", "国外", "居民", "非居民", "外籍", "本籍", "本行", "居住", "高資產",
        "一般", "戶", "户", "客戶", "客户", "帳戶", "账户"];

    /// <summary>A word of a type value: whether it marks the type, and how many tokens it spans.</summary>
    internal readonly record struct Word(bool Marks, int Length);

    /// <summary>Whether every word of the value is allowed (a null word refuses it) and one marks it.</summary>
    internal static bool Holds(List<string> tokens, Func<List<string>, int, Word?> wordAt)
    {
        var (marked, at) = (false, 0);
        while (at < tokens.Count && wordAt(tokens, at) is { } word)
        {
            marked |= word.Marks;
            at += word.Length;
        }
        return at >= tokens.Count && marked;
    }

    internal static bool HoldsNaturalPerson(string value) => Holds(Tokens(value), NaturalWord);

    private static Word? NaturalWord(List<string> tokens, int i)
    {
        var t = tokens[i];
        if (!char.IsAsciiLetter(t[0])) return CjkWords(t, NaturalCjkWords) is { } marks ? new(marks, 1) : null;
        if (NaturalLatinWords.Contains(t)) return new(true, 1);
        return AllowedLatinWords.Contains(t) || IsNonResident(tokens, i) ? new(false, 1) : null;
    }

    // non only as non-resident: Non-individual, Non Person are no natural person.
    internal static bool IsNonResident(List<string> tokens, int i) => tokens[i] == "non" && i + 1 < tokens.Count && tokens[i + 1] == "resident";

    internal static List<string> Tokens(string value) =>
        [.. Separators().Split(TextFolding.Nfkc(value).ToLowerInvariant()).SelectMany(piece => LatinOrOther().Matches(piece).Select(m => m.Value))];

    /// <summary>Null when the run cannot be split wholly into marked and allowed words; else whether one is marked.</summary>
    internal static bool? CjkWords(string run, string[] marked)
    {
        var best = new bool?[run.Length + 1];
        best[run.Length] = false;
        for (var i = run.Length - 1; i >= 0; i--) best[i] = SplitFrom(run, i, marked, best);
        return best[0];
    }

    // best already holds every later position's split.
    private static bool? SplitFrom(string run, int at, string[] marked, bool?[] best)
    {
        bool? split = null;
        foreach (var w in marked.Concat(AllowedCjkWords).Where(w => at + w.Length <= run.Length && string.CompareOrdinal(run, at, w, 0, w.Length) == 0))
            split = best[at + w.Length] is { } rest ? (split ?? false) || rest || marked.Contains(w) : split;
        return split;
    }

    // Any other character (a symbol such as ¬ or ≠) must be part of an allowed word, so it makes the value no natural person.
    [GeneratedRegex(@"[\s()（）\[\]【】,，、/／:：.\-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Separators();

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
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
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

    /// <summary>A blank type is not a person: the reader writes Person only when the field is absent, so an empty one says nothing.</summary>
    internal bool IsPersonRecord => !string.IsNullOrWhiteSpace(RecordType) && TypeWords.HoldsNaturalPerson(RecordType);

    internal static readonly HashSet<string> VesselTypes = new(StringComparer.OrdinalIgnoreCase) { "Vessel", "Ship", "船舶" };

    internal bool IsVesselRecord => VesselTypes.Contains(FoldedRecordType);

    private string FoldedRecordType => TextFolding.Nfkc(RecordType).Trim();

    private static readonly HashSet<string> OrganisationRecordTypes = new(StringComparer.OrdinalIgnoreCase) { "Entity", "Organization", "Organisation", "Company" };

    internal bool IsOrganisationRecord => OrganisationRecordTypes.Contains(FoldedRecordType);

    /// <summary>A vessel record's names are compared as a person's.</summary>
    internal bool ComparesNamesAsOrganisation(ScreenedSubject subject) => subject.IsEntity && IsOrganisationRecord;
}

public sealed record ProfileNotes(
    [property: Description("附註原文")][property: Sensitivity(Sensitivity.Personal)] string Raw,
    [property: Description("在名單檔中的位置（名單資料_<編號>.txt:<行>）")] string Location,
    [property: Description("依原文標籤分出的段落，依原文順序")] IReadOnlyList<ProfileNotePart> Parts)
{
    /// <summary>A spreadsheet cell's limit; it also bounds the cost of NotesEvents.Read.</summary>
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

/// <param name="UpdatedOn">Shown, never a report date.</param>
public sealed record NewsItem(string ProfileId, string? DocumentId, string Title, string? Publisher, PartialDate? PublishedOn, string Text,
    string? Url = null, string? RetrievedOn = null, PartialDate? UpdatedOn = null)
{
    /// <summary>Never blank: the guard NegativesRestOnOneDocument treats a blank source as no source.</summary>
    public string SourceId(ProfileKey profileKey, int index) =>
        !string.IsNullOrWhiteSpace(DocumentId) ? DocumentId : index == 0 ? $"{profileKey}#news" : $"{profileKey}#news-{index + 1}";

    public static string NotesSourceId(ProfileKey profileKey) => $"{profileKey}#notes";

    public static IReadOnlyList<string> SourceIds(ProfileKey profileKey, IReadOnlyList<NewsItem> news) => [.. news.Select((n, i) => n.SourceId(profileKey, i))];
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
public sealed record CandidateRow(string MatchedName, string ProfileId, string? LegacyReason, bool IsRca, ListFlags? Flags = null, string? LegacyDecision = null);
