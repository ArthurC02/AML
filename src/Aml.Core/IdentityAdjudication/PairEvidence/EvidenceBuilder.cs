using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

public static class EvidenceBuilder
{
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(CandidatePair pair)
    {
        var (s, p, news) = (pair.Subject, pair.Profile, pair.Texts.News);
        pair.Findings.AddRange(StatedAgeCheck.InvalidAges(news));
        Evidence?[] compared =
        [
            .. HitPrerequisites.Of(s, p),
            DateOfBirthEvidence(s, p),
            PairDocumentEvidence(pair),
            OtherIdentifierEvidence(s.ReferenceNumber, p.OtherIdentifiers ?? []),
            TemporalEvidence(pair),
            EmploymentEvidence(s, p),
            RelationshipEvidence(s, p),
            RelativeEvidence(EvidenceGroup.CompanyAssociation, SubjectRelatives(s, isEntity: true), p.Relationships.Where(r => r.IsEntity && !r.IsEmployer()).ToList()),
            AddressEvidence(s, p),
            StatedAgeCheck.Check(s, news),
            NewsStatedCheck.CheckBirthDate(s, p, news),
            NewsStatedCheck.CheckGender(s, p, news),
        ];
        return compared.OfType<Evidence>().ToDictionary(v => v.Group);
    }

    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> With(this IReadOnlyDictionary<EvidenceGroup, Evidence> e, Evidence changed) =>
        new Dictionary<EvidenceGroup, Evidence>(e) { [changed.Group] = changed };

    internal static IReadOnlyList<EvidenceGroup>? MissingKeyFields(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        (EvidenceGroup Group, bool OnRecord)[] fields =
        [
            (EvidenceGroup.DateOfBirth, ProfileDatesOfBirth(p).Count > 0),
            (EvidenceGroup.Document, p.Documents?.Any(d => d.ComparableNumber(person: true) is not null) == true),
            (EvidenceGroup.Gender, SourceValues.ComparedGender(p.Gender) is not null),
            (EvidenceGroup.Nationality, ComparedCountries(p.Citizenship).Count > 0),
        ];
        List<EvidenceGroup> missing = [.. fields.Where(f => f.OnRecord && e[f.Group].Status == ComparisonStatus.SubjectMissing).Select(f => f.Group)];
        return missing.Count == 0 ? null : missing;
    }

    internal static Evidence WithNotesBirth(Evidence dob, ScreenedSubject s, NotesEvents.Event born) => dob with
    {
        Detail = ReasonCodes.NotesBirthDateConflict,
        Note = EvidenceNoteWords.NotesBirth(born, s.DateOfBirth, DobToleranceYears),
    };

    internal static HashSet<string> ComparedCountries(IEnumerable<string> values) =>
        values.SelectMany(SourceValues.TypedCountries).ToHashSet(StringComparer.Ordinal);

    internal static bool ReadAsCountries(string value) =>
        SourceValues.NullIfPlaceholder(value) is null || SourceValues.TypedCountries(value).Count > 0 && (Countries.IsAlpha2(value.Trim()) || !SourceValues.CountryValues(value).Ambiguous);

    public const string NotComparable = EvidenceDetails.NotComparable;

    internal static bool IsUnsettled(Evidence? v) =>
        v?.Status is ComparisonStatus.Conflict or ComparisonStatus.Uncertain
        && v.Detail != EvidenceBuilder.NotComparable
        && v.Detail != EvidenceDetails.SameOrganizationPossiblePeriod;

    public static bool AreComparable(Document a, Document b) => a.IsComparableWith(b, person: false);

    private static Evidence PairDocumentEvidence(CandidatePair pair)
    {
        var document = DocumentEvidence(pair.Subject.Document, pair.Profile.Documents ?? [], person: !pair.Subject.IsEntity || pair.Profile.IsPersonRecord);
        return document.Status != ComparisonStatus.Conflict ? document
            : pair.Ids.SharesNumber ? new Evidence(EvidenceGroup.Document, Direction.Neutral, ComparisonStatus.Uncertain)
            : pair.Ids.Conflict ? document with { Detail = ReasonCodes.NationalIdConflict } : document;
    }

    public static Evidence DocumentEvidence(Document? subject, IReadOnlyList<Document> profile, bool person = true)
    {
        const EvidenceGroup g = EvidenceGroup.Document;
        if (subject is null || subject.ComparableNumber(person) is not { } key)
            return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var identified = profile.Select(d => (Document: d, Key: d.ComparableNumber(person))).Where(d => d.Key is not null).ToList();
        if (identified.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var comparable = identified.Where(d => subject.SameKind(d.Document, person)).ToList();
        if (comparable.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, NotComparable);
        if (comparable.All(d => d.Key != key))
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict);
        return !person || subject.DocumentType.IsPersonUnique
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique)
            : new(g, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed);
    }

    public static Evidence? OtherIdentifierEvidence(string? subject, IReadOnlyList<OtherIdentifier> profile)
    {
        const EvidenceGroup g = EvidenceGroup.OtherIdentifier;
        if (subject is null) return profile.Count > 0 ? new(g, Direction.Neutral, ComparisonStatus.SubjectMissing) : null;
        if (profile.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var key = DocumentNumbers.Key(subject);
        return !DocumentNumbers.IsPlaceholderNumber(key) && profile.Any(x => DocumentNumbers.Key(x.Number) == key)
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain);
    }

    internal static Evidence? TemporalEvidence(CandidatePair pair) =>
        pair.Subject.DateOfBirth is not { Precision: DatePrecision.Day } dob ? null
        : TemporalConsistency.RoleConflict(dob, pair.Profile) is { } hard
            ? new(EvidenceGroup.TemporalRole, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, hard)
            : TemporalConsistency.AgeHint(pair) ?? TemporalConsistency.YoungestAtEvent(pair);

    public static Evidence EmploymentEvidence(ScreenedSubject s, SourceProfile p)
    {
        const EvidenceGroup g = EvidenceGroup.Employment;
        var profile = ProfileEmployments(p).Where(e => SourceValues.IsOrganization(e.Organization)).ToList();
        var subject = (s.Employments ?? []).Where(e => SourceValues.IsOrganization(e.Organization)).ToList();
        if (subject.Count == 0) return EmploymentWithoutSubjectEmployer(hasOccupation: s.Occupation is not null, profileHasEmployment: profile.Count > 0);
        if (profile.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);

        var sameOrganization = subject.SelectMany(a => profile, (a, b) => (a, b))
            .Where(x => NameComparison.NameKey(x.a.Organization, true) == NameComparison.NameKey(x.b.Organization, true)).ToList();
        if (sameOrganization.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.DifferentOrganization);
        var overlaps = sameOrganization.Select(x => EmploymentPeriods.Compare(x.a, x.b)).ToList();
        if (overlaps.Contains(EmploymentPeriods.Overlap.Certain))
            return new(g, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod);
        return overlaps.Contains(EmploymentPeriods.Overlap.Possible)
            ? new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameOrganizationPossiblePeriod)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameOrganizationNoCommonPeriod);
    }

    private static List<Employment> ProfileEmployments(SourceProfile p) =>
        p.Roles.Select(r => new Employment(r.Organization, r.Title, r.From, r.To))
            .Concat(p.Relationships.Where(r => r.IsEmployer()).Select(r => new Employment(r.Name, null, null, null)))
            .ToList();

    private static Evidence EmploymentWithoutSubjectEmployer(bool hasOccupation, bool profileHasEmployment)
    {
        const EvidenceGroup g = EvidenceGroup.Employment;
        return hasOccupation && profileHasEmployment
            ? new(g, Direction.Neutral, ComparisonStatus.SubjectMissing, Strength.None, NotComparable)
            : new(g, Direction.Neutral, hasOccupation ? ComparisonStatus.ProfileMissing : ComparisonStatus.SubjectMissing);
    }

    private static Evidence? RelationshipEvidence(ScreenedSubject s, SourceProfile p)
    {
        var (subject, profile) = (SubjectRelatives(s, isEntity: false), p.Relationships.Where(r => !r.IsEntity).ToList());
        return s.IsEntity && !p.IsPersonRecord ? SeniorManagerEvidence(subject, profile) : RelativeEvidence(EvidenceGroup.Relationship, subject, profile);
    }

    private static List<Relative> SubjectRelatives(ScreenedSubject s, bool isEntity) =>
        s.Relatives?.Where(r => r.IsEntity == isEntity).ToList() ?? [];

    public static Evidence? RelativeEvidence(EvidenceGroup g, IReadOnlyList<Relative> subject, IReadOnlyList<ProfileRelationship> profile)
    {
        if (subject.Count == 0 || profile.Count == 0) return RelativesMissing(g, subject.Count == 0, profile.Count == 0);
        var same = subject.FirstOrDefault(a => profile.Any(b => ProfileRelations.Of(a.Relation) == ProfileRelations.Of(b.Relation) && SameName(a, b)));
        return same is null ? new(g, Direction.Neutral, ComparisonStatus.Uncertain)
            : new(g, Direction.Support, ComparisonStatus.Exact, g == EvidenceGroup.CompanyAssociation ? Strength.Low : Strength.Medium,
                $"{EvidenceDetails.SameNamedRelative}:{ProfileRelations.Of(same.Relation)}");
    }

    private static Evidence? SeniorManagerEvidence(List<Relative> subject, List<ProfileRelationship> profile)
    {
        const EvidenceGroup g = EvidenceGroup.Relationship;
        if (subject.Count == 0 || profile.Count == 0) return RelativesMissing(g, subject.Count == 0, profile.Count == 0);
        return subject.Exists(a => profile.Exists(b => SameName(a, b)))
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameNamedSeniorManager)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain);
    }

    private static Evidence? RelativesMissing(EvidenceGroup g, bool subjectMissing, bool profileMissing) =>
        !subjectMissing ? new(g, Direction.Neutral, ComparisonStatus.ProfileMissing)
        : profileMissing ? null : new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);

    private static bool SameName(Relative a, ProfileRelationship b) => NameComparison.CompareNames([a.Name], [b.Name]).Status == ComparisonStatus.Exact;

    public static Evidence AddressEvidence(ScreenedSubject s, SourceProfile p)
    {
        const EvidenceGroup g = EvidenceGroup.Address;
        if (s.Addresses.All(a => a.Country is null)) return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);
        if (p.AddressCountries.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);

        var subjectText = s.Addresses.Where(a => a.State == ValueState.Present).Select(a => a.Normalized ?? a.Raw).ToList();
        var profileText = p.AddressLines ?? [];
        var sharesCountry = s.Addresses.Any(a => a.Country is { } c && p.AddressCountries.Contains(c));
        if (!sharesCountry || subjectText.Count == 0 || profileText.Count == 0)
            return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SoftDifference);

        var keys = subjectText.Select(TaiwanAddresses.Key).OfType<string>().ToHashSet();
        if (profileText.Select(TaiwanAddresses.Key).Any(k => k is not null && keys.Contains(k)))
            return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameAddressNoPeriod);
        var jaccard = subjectText.SelectMany(a => profileText, AddressCompare.Jaccard).Max();
        var similarity = jaccard >= AddressCompare.JaccardThreshold ? "SIMILAR" : "DISSIMILAR";
        return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None,
            EvidenceDetails.SoftAddressDifference(jaccard, similarity));
    }

    public const int DobToleranceYears = IdentityParameters.DobToleranceYears;

    public static readonly IReadOnlyList<int> CalendarYearOffsets = [TaiwanIdentity.MinguoYearOffset];

    public static Evidence DateOfBirthEvidence(ScreenedSubject s, SourceProfile p)
    {
        const EvidenceGroup g = EvidenceGroup.DateOfBirth;
        if (s.DateOfBirth is not { } dob) return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var dobs = ProfileDatesOfBirth(p);
        if (dobs.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);

        if (BirthDateComparison.AgreedPrecision(dob, dobs) is not { } precision)
            return BirthDateComparison.WithinTolerance(dob, dobs) ?? BirthDateComparison.CalendarYearPattern(dob, dobs) ?? BirthDateComparison.Conflict(dob, dobs);
        var status = precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;
        if (BirthDateComparison.AreScattered(dobs))
            return new(g, Direction.Neutral, status, Strength.None, Findings.ProfileMultipleDob);
        return new(g, Direction.Support, status, BirthDateComparison.SupportStrength(precision),
            precision == DatePrecision.Year ? ReasonCodes.BirthYearMatchFullDateNotComparable : null);
    }

    internal static bool ProfileDatesScattered(SourceProfile p) => BirthDateComparison.AreScattered(ProfileDatesOfBirth(p));

    internal static bool NotesBirthDiffers(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.NotesBirthDateConflict;

    internal static bool CalendarYearPattern(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.DobCalendarYearPattern;

    public static IReadOnlyList<PartialDate> ProfileDatesOfBirth(SourceProfile p) => BirthDateComparison.WithoutCovered(p.DatesOfBirth);
}
