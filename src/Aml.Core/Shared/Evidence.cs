using System.ComponentModel;
namespace Aml.Core.Shared;

public enum EvidenceGroup { Name, Gender, Nationality, DateOfBirth, Document, OtherIdentifier, Employment, Relationship, CompanyAssociation, Address, StatedAge, TemporalRole, EntityIdentifier, StatedBirthDate, StatedGender }

public enum Direction { Prerequisite, Support, Conflict, Neutral }

public enum ComparisonStatus { Exact, Partial, Conflict, Uncertain, SubjectMissing, ProfileMissing }

public enum Strength { None, Low, Medium, High, Unique }

public sealed record Evidence(
    [property: Description("證據群組")] EvidenceGroup Group,
    [property: Description("方向：前提、支持、衝突或中性")] Direction Direction,
    [property: Description("比對狀態")] ComparisonStatus Status,
    [property: Description("支持強度（UNIQUE > HIGH > MEDIUM > LOW > NONE）")] Strength Strength = Strength.None,
    [property: Description("細節代碼，見 /api/codes")] string? Detail = null,
    [property: Description("給複核人員的說明文字")][property: Sensitivity(Sensitivity.Personal)] string? Note = null,
    [property: Description("此證據所依據的文件（讀自附加新聞、收到網頁或名單附註文字的證據：STATED_GENDER、STATED_AGE、STATED_BIRTH_DATE，以及 TEMPORAL_ROLE 的 AGE_IMPLAUSIBLE_AT_DOCUMENT）：與說明來源（sources）的 id 相同，附加新聞為其文件編號，沒有時為 <名單鍵>#news、<名單鍵>#news-<n>；收到網頁為網頁編號；名單附註為 <名單鍵>#notes。不符時為記載不同值的文件，相符時為記載相符值的文件；不是讀自文字的證據為 null")] IReadOnlyList<string>? Sources = null)
{
    [property: Description("是否為支持同一人的證據")]
    public bool IsSupport => Direction == Direction.Support;

    // Value equality, the sources compared as a sequence (a list compares by reference).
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
    public const string EntityPageNameAgreement = "ENTITY_PAGE_NAME_AGREEMENT";
    public const string FsWeightNoMatch = "FS_WEIGHT_NO_MATCH";
    public const string FsWeightMatch = "FS_WEIGHT_MATCH";
    public const string FsWeightNegativesOneDocument = "FS_WEIGHT_NEGATIVES_ONE_DOCUMENT";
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
    // The equal identifier that concluded an entity MATCH is a ship's IMO number, not a registration number.
    public const string SameImoNumber = "SAME_IMO_NUMBER";
    public const string SameAddressNoPeriod = "SAME_ADDRESS_NO_PERIOD";
    public const string NotIdenticalAfterNormalization = "NOT_IDENTICAL_AFTER_NORMALIZATION";
    public const string RedactedName = "REDACTED_NAME";
    // The organisation name comparison of a legal person and a firm named on a received page.
    public const string OrgNameFull = "ORG_NAME_FULL";
    public const string OrgNameStem = "ORG_NAME_STEM";
    public const string OrgNameStemShort = "ORG_NAME_STEM_SHORT";
}

public static class Findings
{
    public const string HistoricalAdminDivision = "HISTORICAL_ADMIN_DIVISION";
    public const string PostalCodeOnly = "POSTAL_CODE_ONLY";
    public const string DuplicatedAddressLine = "DUPLICATED_ADDRESS_LINE";
    public const string ProfileMultipleDob = "PROFILE_MULTIPLE_DOB";
    public const string VariantCharacters = "VARIANT_CHARACTERS";
    public const string RomanizationVariant = "ROMANIZATION_VARIANT";
    // Written with the field: UNPARSEABLE:<field>.
    public const string Unparseable = "UNPARSEABLE";
    public const string FieldConflict = "FIELD_CONFLICT";
    // Written with the field: AMBIGUOUS:<field>. A country value that maps to no single country, or dates of death that
    // differ; left out of comparison.
    public const string Ambiguous = "AMBIGUOUS";
    // Written with the field: DATE_AFTER_ANALYSIS_DATE:<field>. A date after the analysis date is no date; left out of comparison.
    public const string DateAfterAnalysisDate = "DATE_AFTER_ANALYSIS_DATE";
    // The Profile's date of death field, as the export labels it (UNPARSEABLE:Date of Death, AMBIGUOUS:Date of Death).
    public const string DateOfDeathField = "Date of Death";
    // Written with the field: FIELD_TRUNCATED:<field>. A text field cut at the reader's limit; only its first part is kept.
    public const string FieldTruncated = "FIELD_TRUNCATED";
    // The Profile notes cut at the reader's limit: what the cut tail says is not read.
    public const string NotesTruncated = FieldTruncated + ":ProfileNotes";
    // The Profile notes a pair's rules read were not read (over ProfileNotes.MaxCharacters): what they say is
    // unknown, so the pair is not concluded MATCH as if they said nothing.
    public const string NotesUnparseable = Unparseable + ":ProfileNotes";
    // A page person only the news models read: the name forms are the model's reading, never identity evidence.
    public const string ModelRead = "MODEL_READ";
}
