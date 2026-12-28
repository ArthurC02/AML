using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Addresses;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

public static class EvidenceBuilder
{
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(CandidatePair pair)
    {
        var (subject, profile, news) = (pair.Subject, pair.Profile, pair.Texts.News);
        pair.Findings.AddRange(StatedAgeCheck.InvalidAges(news));
        Evidence?[] compared =
        [
            AlertPrerequisites.NameEvidence(subject, profile),
            AlertPrerequisites.GenderEvidence(subject.Gender, profile.Gender),
            AlertPrerequisites.NationalityEvidence(subject.StatedNationalities.Codes, profile.StatedCitizenship.Codes),
            DateOfBirthEvidence(subject, profile),
            PairDocumentEvidence(pair),
            OtherIdentifierEvidence(subject.ReferenceNumber, profile.OtherIdentifiers ?? []),
            TemporalEvidence(pair),
            EmploymentEvidence(subject, profile),
            RelationshipEvidence(subject, profile),
            RelativeEvidence(EvidenceGroup.CompanyAssociation, SubjectRelatives(subject, isEntity: true), profile.Relationships.Where(r => r.IsEntity && !r.IsEmployer()).ToList()),
            AddressEvidence(subject, profile),
            StatedAgeCheck.Check(subject, news),
            NewsStatedCheck.CheckBirthDate(subject, profile, news),
            NewsStatedCheck.CheckGender(subject, profile, news),
        ];
        return compared.OfType<Evidence>().ToDictionary(v => v.Group);
    }

    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> With(this IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, Evidence changed) =>
        new Dictionary<EvidenceGroup, Evidence>(evidence) { [changed.Group] = changed };

    internal static IReadOnlyList<EvidenceGroup>? MissingKeyFields(SourceProfile profile, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
    {
        (EvidenceGroup Group, bool OnRecord)[] fields =
        [
            (EvidenceGroup.DateOfBirth, profile.DatesOfBirth.Count > 0),
            (EvidenceGroup.Document, profile.Identifications?.Any(d => d.ComparableNumber(person: true) is not null) == true),
            (EvidenceGroup.Gender, profile.Gender is not null),
            (EvidenceGroup.Nationality, profile.StatedCitizenship.Codes.Count > 0),
        ];
        List<EvidenceGroup> missing = [.. fields.Where(f => f.OnRecord && evidence[f.Group].Status == ComparisonStatus.SubjectMissing).Select(f => f.Group)];
        return missing.Count == 0 ? null : missing;
    }

    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> WithNotesBirth(IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, ScreenedSubject subject, NotesEvents.Event? born) =>
        born is null ? evidence : evidence.With(evidence[EvidenceGroup.DateOfBirth] with
        {
            Detail = ReasonCodes.NotesBirthDateConflict,
            Note = EvidenceNoteWords.NotesBirth(born, subject.DateOfBirth),
        });

    private static Evidence PairDocumentEvidence(CandidatePair pair)
    {
        var document = DocumentEvidence(pair.Subject.Identification, pair.Profile.Identifications ?? [], person: !pair.Subject.IsEntity || pair.Profile.IsPersonRecord);
        if (document.Status != ComparisonStatus.Conflict) return document;
        if (pair.Ids.SharesNumber) return new Evidence(EvidenceGroup.Document, Direction.Neutral, ComparisonStatus.Uncertain);
        return pair.Ids.Conflict ? document with { Detail = ReasonCodes.NationalIdConflict } : document;
    }

    public static Evidence DocumentEvidence(PartyIdentification? subject, IReadOnlyList<PartyIdentification> profile, bool person = true)
    {
        const EvidenceGroup group = EvidenceGroup.Document;
        if (subject is null || subject.ComparableNumber(person) is not { } key)
            return new(group, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var identified = profile.Select(d => (Identification: d, Key: d.ComparableNumber(person))).Where(d => d.Key is not null).ToList();
        if (identified.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var comparable = identified.Where(d => subject.SameKind(d.Identification, person)).ToList();
        if (comparable.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.NotComparable);
        if (comparable.All(d => d.Key != key))
            return new(group, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict);
        return !person || subject.IdentificationType.IsPersonUnique
            ? new(group, Direction.Support, ComparisonStatus.Exact, Strength.Unique)
            : new(group, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed);
    }

    public static Evidence? OtherIdentifierEvidence(string? subject, IReadOnlyList<OtherIdentifier> profile)
    {
        const EvidenceGroup group = EvidenceGroup.OtherIdentifier;
        if (subject is null) return profile.Count > 0 ? new(group, Direction.Neutral, ComparisonStatus.SubjectMissing) : null;
        if (profile.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var key = NameComparison.NameKey(subject);
        return !IdentificationNumbers.IsPlaceholderNumber(key) && profile.Any(x => NameComparison.NameKey(x.Number) == key)
            ? new(group, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed)
            : new(group, Direction.Neutral, ComparisonStatus.Uncertain);
    }

    internal static Evidence? TemporalEvidence(CandidatePair pair)
    {
        var (s, p, texts) = (pair.Subject, pair.Profile, pair.Texts);
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob) return null;
        if (TemporalConsistency.RoleConflict(dob, p) is { } hard) return new(EvidenceGroup.TemporalRole, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, hard);
        if (TemporalConsistency.ImplausibleAgeAtDocument(s, p, texts.News) is { } d)
            return TemporalConsistency.Implausible(EvidenceNoteWords.AgeAtNewsItem(d), texts.News[d.Item - 1].SourceId);
        if (TemporalConsistency.ImplausibleAgeInNotes(s, p, texts.Notes) is { } n)
            return TemporalConsistency.Implausible(EvidenceNoteWords.AgeInNotes(n), NewsItem.NotesSourceId(p.ProfileKey));
        return TemporalConsistency.YoungestAtEvent(pair);
    }

    public static Evidence EmploymentEvidence(ScreenedSubject subject, SourceProfile profile)
    {
        const EvidenceGroup group = EvidenceGroup.Employment;
        var listed = EmploymentPeriods.Of(profile).Where(e => SourceValues.HasValue(e.Organization)).ToList();
        var own = (subject.Employments ?? []).Where(e => SourceValues.HasValue(e.Organization)).ToList();
        if (own.Count == 0) return EmploymentWithoutSubjectEmployer(hasOccupation: subject.Occupation is not null, profileHasEmployment: listed.Count > 0);
        if (listed.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);

        var sameOrganization = own.SelectMany(_ => listed, (o, l) => (Own: o, Listed: l))
            .Where(x => NameComparison.NameKey(x.Own.Organization, true) == NameComparison.NameKey(x.Listed.Organization, true)).ToList();
        if (sameOrganization.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.DifferentOrganization);
        var overlaps = sameOrganization.Select(x => EmploymentPeriods.Compare(x.Own, x.Listed)).ToList();
        if (overlaps.Contains(EmploymentPeriods.Overlap.Certain))
            return new(group, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod);
        return overlaps.Contains(EmploymentPeriods.Overlap.Possible)
            ? new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameOrganizationPossiblePeriod)
            : new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameOrganizationNoCommonPeriod);
    }

    private static Evidence EmploymentWithoutSubjectEmployer(bool hasOccupation, bool profileHasEmployment)
    {
        const EvidenceGroup group = EvidenceGroup.Employment;
        if (!hasOccupation) return new(group, Direction.Neutral, ComparisonStatus.SubjectMissing);
        return profileHasEmployment
            ? new(group, Direction.Neutral, ComparisonStatus.SubjectMissing, Strength.None, EvidenceDetails.NotComparable)
            : new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);
    }

    private static Evidence? RelationshipEvidence(ScreenedSubject subject, SourceProfile profile)
    {
        var (relatives, related) = (SubjectRelatives(subject, isEntity: false), profile.Relationships.Where(r => !r.IsEntity).ToList());
        return subject.IsEntity && !profile.IsPersonRecord ? SeniorManagerEvidence(relatives, related) : RelativeEvidence(EvidenceGroup.Relationship, relatives, related);
    }

    private static List<Relative> SubjectRelatives(ScreenedSubject subject, bool isEntity) =>
        subject.Relatives?.Where(r => r.IsEntity == isEntity).ToList() ?? [];

    public static Evidence? RelativeEvidence(EvidenceGroup group, IReadOnlyList<Relative> relatives, IReadOnlyList<ProfileRelationship> related)
    {
        if (relatives.Count == 0 || related.Count == 0) return RelativesMissing(group, relatives.Count == 0, related.Count == 0);
        var same = relatives.FirstOrDefault(own => related.Any(listed => ProfileRelations.Of(own.Relation) == ProfileRelations.Of(listed.Relation) && SameName(own, listed)));
        if (same is null) return new(group, Direction.Neutral, ComparisonStatus.Uncertain);
        return new(group, Direction.Support, ComparisonStatus.Exact, group == EvidenceGroup.CompanyAssociation ? Strength.Low : Strength.Medium,
            $"{EvidenceDetails.SameNamedRelative}:{ProfileRelations.Of(same.Relation)}");
    }

    private static Evidence? SeniorManagerEvidence(List<Relative> relatives, List<ProfileRelationship> related)
    {
        const EvidenceGroup group = EvidenceGroup.Relationship;
        if (relatives.Count == 0 || related.Count == 0) return RelativesMissing(group, relatives.Count == 0, related.Count == 0);
        return relatives.Exists(own => related.Exists(listed => SameName(own, listed)))
            ? new(group, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameNamedSeniorManager)
            : new(group, Direction.Neutral, ComparisonStatus.Uncertain);
    }

    private static Evidence? RelativesMissing(EvidenceGroup group, bool subjectMissing, bool profileMissing)
    {
        if (!subjectMissing) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);
        return profileMissing ? null : new(group, Direction.Neutral, ComparisonStatus.SubjectMissing);
    }

    private static bool SameName(Relative own, ProfileRelationship listed) => NameComparison.CompareNames([own.Name], [listed.Name]).Status == ComparisonStatus.Exact;

    public static Evidence AddressEvidence(ScreenedSubject subject, SourceProfile profile)
    {
        const EvidenceGroup group = EvidenceGroup.Address;
        if (subject.Addresses.All(a => a.Country is null)) return new(group, Direction.Neutral, ComparisonStatus.SubjectMissing);
        if (profile.AddressCountries.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);

        var subjectText = subject.Addresses.Where(a => !a.IsPostalCodeOnly).Select(a => a.Normalized ?? a.Raw).ToList();
        var profileText = profile.AddressLines ?? [];
        var sharesCountry = subject.Addresses.Any(a => a.Country is { } country && profile.AddressCountries.Contains(country));
        if (!sharesCountry || subjectText.Count == 0 || profileText.Count == 0)
            return new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SoftDifference);

        var keys = subjectText.Select(TaiwanAddresses.Key).OfType<string>().ToHashSet();
        if (profileText.Select(TaiwanAddresses.Key).Any(k => k is not null && keys.Contains(k)))
            return new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameAddressNoPeriod);
        var jaccard = subjectText.SelectMany(a => profileText, AddressCompare.Jaccard).Max();
        return new(group, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None,
            EvidenceDetails.SoftAddressDifference(jaccard, similar: jaccard >= AddressCompare.JaccardThreshold));
    }

    public static readonly IReadOnlyList<int> CalendarYearOffsets = [TaiwanIdentity.MinguoYearOffset];

    public static Evidence DateOfBirthEvidence(ScreenedSubject subject, SourceProfile profile)
    {
        const EvidenceGroup group = EvidenceGroup.DateOfBirth;
        if (subject.DateOfBirth is not { } dob) return new(group, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var dobs = BirthDateComparison.WithoutCovered(profile.DatesOfBirth);
        if (dobs.Count == 0) return new(group, Direction.Neutral, ComparisonStatus.ProfileMissing);

        if (BirthDateComparison.AgreedPrecision(dob, dobs) is not { } precision)
            return BirthDateComparison.WithinTolerance(dob, dobs) ?? BirthDateComparison.CalendarYearPattern(dob, dobs) ?? BirthDateComparison.Conflict(dob, dobs);
        var status = precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;
        if (BirthDateComparison.AreScattered(dobs))
            return new(group, Direction.Neutral, status, Strength.None, Findings.ProfileMultipleDob);
        return new(group, Direction.Support, status, BirthDateComparison.SupportStrength(precision),
            precision == DatePrecision.Year ? ReasonCodes.BirthYearMatchFullDateNotComparable : null);
    }
}
