using System.ComponentModel;
using System.Globalization;
namespace Aml.Core.SharedKernel;

public enum EvidenceGroup { Name, Gender, Nationality, DateOfBirth, Document, OtherIdentifier, Employment, Relationship, CompanyAssociation, Address, StatedAge, TemporalRole, EntityIdentifier, StatedBirthDate, StatedGender }

public enum Direction { Prerequisite, Support, Conflict, Neutral }

public enum ComparisonStatus { Exact, Partial, Conflict, Uncertain, SubjectMissing, ProfileMissing }

public enum Strength { None, Low, Medium, High, Unique }

/// <summary>identity-adjudication.md#organisation-name-comparison.</summary>
public enum OrganisationNameLevel { Full, Stem, ShortStem, Different, CrossScript, SubjectUnnamed, ProfileUnnamed }

/// <summary>Decided only by <c>Normalization.NameForms.OrganisationNames.Compare</c>.</summary>
public sealed record OrganisationNameComparison(
    [property: Description("比對層級")] OrganisationNameLevel Level,
    [property: Description("相同名稱主體的字數（STEM、SHORT_STEM）")] int? StemLength = null,
    [property: Description("受檢對象相符的名稱寫法")][property: Sensitivity(Sensitivity.Personal)] string? SubjectForm = null,
    [property: Description("名單相符的名稱寫法")][property: Sensitivity(Sensitivity.Personal)] string? ProfileForm = null)
{
    public bool Agrees => Level is OrganisationNameLevel.Full or OrganisationNameLevel.Stem or OrganisationNameLevel.ShortStem;

    /// <summary>DIFFERENT is CONFLICT without a detail: never an agreement, never a ground of NO_MATCH.</summary>
    public (ComparisonStatus Status, string? Detail) AsEvidence => Level switch
    {
        OrganisationNameLevel.Full => (ComparisonStatus.Exact, EvidenceDetails.OrgNameFull),
        OrganisationNameLevel.Stem => (ComparisonStatus.Partial, EvidenceDetails.OrgNameStem),
        OrganisationNameLevel.ShortStem => (ComparisonStatus.Partial, EvidenceDetails.OrgNameStemShort),
        OrganisationNameLevel.Different => (ComparisonStatus.Conflict, null),
        OrganisationNameLevel.CrossScript => (ComparisonStatus.Uncertain, EvidenceDetails.NotComparableCrossScript),
        OrganisationNameLevel.SubjectUnnamed => (ComparisonStatus.SubjectMissing, null),
        _ => (ComparisonStatus.ProfileMissing, null),
    };
}

/// <summary>Cjk and Other: each script's names, for the explanation's two name rows.</summary>
public sealed record OrganisationNameEvidence(OrganisationNameComparison Names, OrganisationNameComparison Cjk, OrganisationNameComparison Other);

public sealed record Evidence(
    [property: Description("證據群組")] EvidenceGroup Group,
    [property: Description("方向：前提、支持、不一致或中性")] Direction Direction,
    [property: Description("比對狀態")] ComparisonStatus Status,
    [property: Description("支持強度（UNIQUE > HIGH > MEDIUM > LOW > NONE）")] Strength Strength = Strength.None,
    [property: Description("細節代碼，見 /api/v1/codes")] string? Detail = null,
    [property: Description("給複核人員的說明文字")][property: Sensitivity(Sensitivity.Personal)] string? Note = null,
    [property: Description("此證據所依據的文件（讀自附加新聞、收到網頁、裁判書或名單附註文字的證據：STATED_GENDER、STATED_AGE、STATED_BIRTH_DATE，以及 TEMPORAL_ROLE 的 AGE_IMPLAUSIBLE_AT_DOCUMENT）：與說明來源（sources）的 id 相同，附加新聞為其文件編號，沒有時為 <名單鍵>#news、<名單鍵>#news-<n>；收到網頁為網頁編號；裁判書為 JY:<judgmentId>；名單附註為 <名單鍵>#notes。不符時為記載不同值的文件，相符時為記載相符值的文件；不是讀自文字的證據為 null")] IReadOnlyList<string>? Sources = null)
{
    [property: Description("是否為支持同一人的證據")]
    public bool IsSupport => Direction == Direction.Support;

    /// <summary>On the NAME evidence of an organisation pair only; read in the process, not stored or compared.</summary>
    public OrganisationNameEvidence? OrganisationNames { get; init; }

    // The sources compared as a sequence: a list compares by reference.
    public bool Equals(Evidence? other) =>
        other is not null && (Group, Direction, Status, Strength, Detail, Note) == (other.Group, other.Direction, other.Status, other.Strength, other.Detail, other.Note)
        && (Sources is null ? other.Sources is null : other.Sources is not null && Sources.SequenceEqual(other.Sources, StringComparer.Ordinal));

    public override int GetHashCode() => HashCode.Combine(Group, Direction, Status, Strength, Detail, Note, Sources?.Count);
}

public static class ReasonCodes
{
    public const string TemporallyPlausible = "TEMPORALLY_PLAUSIBLE";
    public const string ImpossibleAgeAtReportedEvent = "IMPOSSIBLE_AGE_AT_REPORTED_EVENT";
    public const string AgeImplausibleAtDocument = "AGE_IMPLAUSIBLE_AT_DOCUMENT";
    public const string FullDobConflict = "FULL_DOB_CONFLICT";
    public const string DobConflict = "DOB_CONFLICT";
    public const string DocumentIdentityConflict = "DOCUMENT_IDENTITY_CONFLICT";
    public const string NationalIdConflict = "NATIONAL_ID_CONFLICT";
    public const string UniqueIdentifierAgreement = "UNIQUE_IDENTIFIER_AGREEMENT";
    public const string StrongSupportCombination = "STRONG_SUPPORT_COMBINATION";
    public const string ConsistentAtAvailablePrecision = "CONSISTENT_AT_AVAILABLE_PRECISION";
    public const string PartialSupportOnly = "PARTIAL_SUPPORT_ONLY";
    public const string NoNonPrerequisiteSupport = "NO_NON_PREREQUISITE_SUPPORT";
    public const string NoBilateralDirectIdentifier = "NO_BILATERAL_DIRECT_IDENTIFIER";
    public const string BirthYearMatchFullDateNotComparable = "BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE";
    public const string DobAgreesWithinTolerance = "DOB_AGREES_WITHIN_TOLERANCE";
    public const string DobCalendarYearPattern = "DOB_CALENDAR_YEAR_PATTERN";
    public const string AgeCompatibleAtReport = "AGE_COMPATIBLE_AT_REPORT";
    public const string AgeDifferenceAtReport = "AGE_DIFFERENCE_AT_REPORT";
    public const string AgeNotComparable = "AGE_NOT_COMPARABLE";
    public const string NewsBirthDateAgrees = "NEWS_BIRTH_DATE_AGREES";
    public const string NewsBirthDateDifference = "NEWS_BIRTH_DATE_DIFFERENCE";
    public const string NewsBirthDateAmbiguous = "NEWS_BIRTH_DATE_AMBIGUOUS";
    public const string PageBirthDateWithinTolerance = "PAGE_BIRTH_DATE_WITHIN_TOLERANCE";
    public const string StatedDobConflict = "STATED_DOB_CONFLICT";
    public const string NewsGenderAgrees = "NEWS_GENDER_AGREES";
    public const string NewsGenderDifference = "NEWS_GENDER_DIFFERENCE";
    public const string ImpossibleRoleAtReportedEvent = "IMPOSSIBLE_ROLE_AT_REPORTED_EVENT";
    public const string DeathBeforeCustomerBirth = "DEATH_BEFORE_CUSTOMER_BIRTH";
    public const string NonPersonSubjectReview = "NON_PERSON_SUBJECT_REVIEW";
    public const string GenderConflict = "GENDER_CONFLICT";
    public const string NativeNameConflict = "NATIVE_NAME_CONFLICT";
    public const string NotesBirthDateConflict = "NOTES_BIRTH_DATE_CONFLICT";
    public const string DeathBeforeAccountOpening = "DEATH_BEFORE_ACCOUNT_OPENING";
    public const string SourceQualityDowngrade = "SOURCE_QUALITY_DOWNGRADE";
    public const string DirectEntityIdentifierMatch = "DIRECT_ENTITY_IDENTIFIER_MATCH";
    public const string EntityIdentifierAgreement = "ENTITY_IDENTIFIER_AGREEMENT";
    public const string EntityIdentifierConflict = "ENTITY_IDENTIFIER_CONFLICT";
    public const string EntitySeniorManagerAgreement = "ENTITY_SENIOR_MANAGER_AGREEMENT";
    public const string EntityNameAgreement = "ENTITY_NAME_AGREEMENT";
    public const string FsWeightNoMatch = "FS_WEIGHT_NO_MATCH";
    public const string FsWeightMatch = "FS_WEIGHT_MATCH";
    public const string FsWeightNegativesOneDocument = "FS_WEIGHT_NEGATIVES_ONE_DOCUMENT";
    public const string EvidenceAgainstWithoutSupport = "EVIDENCE_AGAINST_WITHOUT_SUPPORT";
}

public static class EvidenceDetails
{
    public const string NotComparable = "NOT_COMPARABLE";
    public const string NotADocument = "NOT_A_DOCUMENT";
    public const string SameIdentifierNatureUnconfirmed = "SAME_IDENTIFIER_NATURE_UNCONFIRMED";
    public const string DifferentOrganization = "DIFFERENT_ORGANIZATION";
    public const string SameOrganizationSamePeriod = "SAME_ORGANIZATION_SAME_PERIOD";
    public const string SameOrganizationPossiblePeriod = "SAME_ORGANIZATION_POSSIBLE_PERIOD";
    public const string SameOrganizationNoCommonPeriod = "SAME_ORGANIZATION_NO_COMMON_PERIOD";
    // Written with the relation: SAME_NAMED_RELATIVE:SPOUSE.
    public const string SameNamedRelative = "SAME_NAMED_RELATIVE";
    public const string SameNamedSeniorManager = "SAME_NAMED_SENIOR_MANAGER";
    public const string SoftDifference = "SOFT_DIFFERENCE";
    public const string SameImoNumber = "SAME_IMO_NUMBER";
    public const string SameAddressNoPeriod = "SAME_ADDRESS_NO_PERIOD";
    public const string NotIdenticalAfterNormalization = "NOT_IDENTICAL_AFTER_NORMALIZATION";
    public const string RedactedName = "REDACTED_NAME";
    public const string NotComparableCrossScript = "NOT_COMPARABLE_CROSS_SCRIPT";
    public const string OrgNameFull = "ORG_NAME_FULL";
    public const string OrgNameStem = "ORG_NAME_STEM";
    public const string OrgNameStemShort = "ORG_NAME_STEM_SHORT";

    public const char Separator = '；';

    public static string Joined(IEnumerable<string> codes) => string.Join(Separator, codes);

    public static string WithCode(string? detail, string code) => detail is null ? code : $"{detail}{Separator}{code}";

    public static string SoftAddressDifference(double jaccard, string similarity) =>
        string.Create(CultureInfo.InvariantCulture, $"{SoftDifference}（Jaccard {jaccard:0.00}，{similarity}）");

    public static string NameNotIdentical(double jaroWinkler, int levenshtein, string similarity) =>
        string.Create(CultureInfo.InvariantCulture, $"{NotIdenticalAfterNormalization}（Jaro-Winkler {jaroWinkler:0.00}，Levenshtein {levenshtein}，{similarity}）");
}

public static class Findings
{
    public const string HistoricalAdminDivision = "HISTORICAL_ADMIN_DIVISION";
    public const string PostalCodeOnly = "POSTAL_CODE_ONLY";
    public const string DuplicatedAddressLine = "DUPLICATED_ADDRESS_LINE";
    public const string ProfileMultipleDob = "PROFILE_MULTIPLE_DOB";
    public const string VariantCharacters = "VARIANT_CHARACTERS";
    public const string RomanizationVariant = "ROMANIZATION_VARIANT";
    // UNPARSEABLE, AMBIGUOUS, DATE_AFTER_ANALYSIS_DATE and FIELD_TRUNCATED are written with the field: UNPARSEABLE:<field>.
    public const string Unparseable = "UNPARSEABLE";
    public const string FieldConflict = "FIELD_CONFLICT";
    public const string Ambiguous = "AMBIGUOUS";
    public const string DateAfterAnalysisDate = "DATE_AFTER_ANALYSIS_DATE";
    public const string DateOfDeathField = "Date of Death";
    public const string FieldTruncated = "FIELD_TRUNCATED";
    public const string NotesTruncated = FieldTruncated + ":ProfileNotes";
    // Notes not read: what they say is unknown, so the pair is not concluded MATCH as if they said nothing.
    public const string NotesUnparseable = Unparseable + ":ProfileNotes";
    public const string ModelRead = "MODEL_READ";
}
