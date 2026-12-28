using System.ComponentModel;
using System.Globalization;
namespace Aml.Core.SharedKernel;

public enum EvidenceGroup { Name, Gender, Nationality, DateOfBirth, IdentityDocument, OtherIdentifier, Employment, Relationship, CompanyAssociation, Address, StatedAge, TemporalRole, EntityIdentifier, StatedBirthDate, StatedGender }

public enum Direction { Prerequisite, Support, Conflict, Neutral }

public enum ComparisonStatus { Exact, Partial, Conflict, Uncertain, SubjectMissing, ProfileMissing }

public enum Strength { None, Low, Medium, High, Unique }

public enum OrganisationNameLevel { Full, Stem, ShortStem, Different, CrossScript, SubjectUnnamed, ProfileUnnamed }

public sealed record OrganisationNameComparison(
    [property: Description("比對層級")] OrganisationNameLevel Level,
    [property: Description("相同名稱主體的字數（STEM、SHORT_STEM）")] int? StemLength = null,
    [property: Description("受檢對象相符的名稱寫法")][property: Sensitivity(Sensitivity.Personal)] string? SubjectForm = null,
    [property: Description("名單相符的名稱寫法")][property: Sensitivity(Sensitivity.Personal)] string? ProfileForm = null)
{
    public bool Agrees => Level is OrganisationNameLevel.Full or OrganisationNameLevel.Stem or OrganisationNameLevel.ShortStem;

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

    public OrganisationNameEvidence? OrganisationNames { get; init; }

    public bool Equals(Evidence? other) =>
        other is not null && (Group, Direction, Status, Strength, Detail, Note) == (other.Group, other.Direction, other.Status, other.Strength, other.Detail, other.Note)
        && (Sources is null ? other.Sources is null : other.Sources is not null && Sources.SequenceEqual(other.Sources, StringComparer.Ordinal));

    public override int GetHashCode() => HashCode.Combine(Group, Direction, Status, Strength, Detail, Note, Sources?.Count);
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

    public static string SoftAddressDifference(double jaccard, bool similar) =>
        string.Create(CultureInfo.InvariantCulture, $"{SoftDifference}（Jaccard {jaccard:0.00}，{Similarity(similar)}）");

    public static string NameNotIdentical(double jaroWinkler, int levenshtein, bool similar) =>
        string.Create(CultureInfo.InvariantCulture, $"{NotIdenticalAfterNormalization}（Jaro-Winkler {jaroWinkler:0.00}，Levenshtein {levenshtein}，{Similarity(similar)}）");

    private static string Similarity(bool similar) => similar ? "SIMILAR" : "DISSIMILAR";
}
