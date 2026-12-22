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
        var (s, p, news, texts, ids) = (pair.Subject, pair.Profile, pair.News, pair.Texts, pair.Ids);
        var e = new Dictionary<EvidenceGroup, Evidence>();
        void Add(Evidence? evidence)
        {
            if (evidence is not null) e[evidence.Group] = evidence;
        }

        foreach (var prerequisite in HitPrerequisites(s, p)) Add(prerequisite);
        Add(DateOfBirthEvidence(s, p));
        var document = DocumentEvidence(s.Document, p.Documents ?? [], person: !s.IsEntity || p.IsPersonRecord);
        Add(document.Status != ComparisonStatus.Conflict ? document
            : ids.SharesNumber ? new Evidence(EvidenceGroup.Document, Direction.Neutral, ComparisonStatus.Uncertain)
            : ids.Conflict ? document with { Detail = ReasonCodes.NationalIdConflict } : document);
        Add(OtherIdentifierEvidence(s.ReferenceNumber, p.OtherIdentifiers ?? []));
        Add(TemporalEvidence(s, p, news, hint: true, texts));
        Add(EmploymentEvidence(s, p));
        Add(RelativeEvidence(EvidenceGroup.Relationship, SubjectRelatives(s, isEntity: false),
            p.Relationships.Where(r => !r.IsEntity).ToList(), Strength.Medium, seniorManagers: s.IsEntity && !p.IsPersonRecord));
        Add(RelativeEvidence(EvidenceGroup.CompanyAssociation, SubjectRelatives(s, isEntity: true),
            p.Relationships.Where(r => r.IsEntity && !r.IsEmployer()).ToList(), Strength.Low));
        Add(AddressEvidence(s, p));
        // Evidence read from a text carries the items it rests on (Evidence.Sources): NegativesRestOnOneDocument reads them.
        var sources = NewsItem.SourceIds(p.ProfileKey, news);
        Add(StatedAgeCheck.Check(s, news, texts.News, pair.Findings, sources));
        Add(NewsStatedCheck.CheckBirthDate(s, p, texts.Stated, e[EvidenceGroup.DateOfBirth], sources));
        Add(NewsStatedCheck.CheckGender(s, p, texts.Stated, sources));
        return e;
    }

    /// <summary>The key fields the record holds a comparable value of and the subject none; null when there is none.</summary>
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

    // Per script as well, for the explanation's two name rows.
    private static OrganisationNameEvidence OrganisationNamesOf(ScreenedSubject s, SourceProfile p) => new(
        OrganisationNames.Compare(s.Names, p.Names),
        OrganisationNames.Compare(s.Names.Where(CjkText.HasCjk), p.Names.Where(CjkText.HasCjk)),
        OrganisationNames.Compare(s.Names.Where(n => !CjkText.HasCjk(n)), p.Names.Where(n => !CjkText.HasCjk(n))));

    private static IEnumerable<Evidence> HitPrerequisites(ScreenedSubject s, SourceProfile p)
    {
        var organisation = p.ComparesNamesAsOrganisation(s) ? OrganisationNamesOf(s, p) : null;
        var (nameStatus, nameDetail) = organisation?.Names.AsEvidence ?? NameComparison.CompareNames(s.Names, p.Names);
        var (subjectGender, profileGender) = (SourceValues.ComparedGender(s.Gender), SourceValues.ComparedGender(p.Gender));
        var gender = Compare(subjectGender is null, profileGender is null, () => subjectGender == profileGender);
        var subjectCountries = ComparedCountries(s.Nationalities);
        var profileCountries = ComparedCountries(p.Citizenship);
        var nationality = Compare(subjectCountries.Count == 0, profileCountries.Count == 0, () => subjectCountries.Overlaps(profileCountries));
        // A signal beside the status, never a conflict status (docs/domain/identity-rules.md#native-script-name-conflict).
        var native = organisation is not null ? null : NativeNames.Find(s.Names, p.Names, nameStatus, nameDetail);
        return
        [
            native is var (c, n)
                ? new(EvidenceGroup.Name, Direction.Prerequisite, nameStatus, Strength.None, EvidenceDetails.WithCode(nameDetail, ReasonCodes.NativeNameConflict),
                    EvidenceNoteWords.NativeNameDiffers(c, p.ProfileKey, n))
                : Prerequisite(EvidenceGroup.Name, nameStatus, nameDetail) with { OrganisationNames = organisation },
            Prerequisite(EvidenceGroup.Gender, gender, gender == ComparisonStatus.Conflict ? ReasonCodes.GenderConflict : null),
            Prerequisite(EvidenceGroup.Nationality, nationality),
        ];
    }

    internal static HashSet<string> ComparedCountries(IEnumerable<string> values) =>
        values.SelectMany(SourceValues.TypedCountries).ToHashSet(StringComparer.Ordinal);

    internal static bool ReadAsCountries(string value) =>
        SourceValues.NullIfPlaceholder(value) is null || SourceValues.TypedCountries(value).Count > 0 && (Countries.IsAlpha2(value.Trim()) || !SourceValues.CountryValues(value).Ambiguous);

    private static Evidence Prerequisite(EvidenceGroup g, ComparisonStatus status, string? detail = null) =>
        new(g, Direction.Prerequisite, status, Strength.None, detail);

    private static List<Relative> SubjectRelatives(ScreenedSubject s, bool isEntity) =>
        s.Relatives?.Where(r => r.IsEntity == isEntity).ToList() ?? [];

    public const string NotComparable = EvidenceDetails.NotComparable;

    internal static bool IsUnsettled(Evidence? v) =>
        v?.Status is ComparisonStatus.Conflict or ComparisonStatus.Uncertain
        && v.Detail != EvidenceBuilder.NotComparable
        && v.Detail != EvidenceDetails.SameOrganizationPossiblePeriod;

    public static bool AreComparable(Document a, Document b) => a.IsComparableWith(b, person: false);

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
        // For a person only a type issued to one natural person identifies; another agreeing number is the weakest support.
        return !person || subject.DocumentType.IsPersonUnique
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique)
            : new(g, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed);
    }

    /// <summary>A different number is never a conflict: the identifier's nature is unconfirmed. A placeholder number never
    /// supports (docs/domain/identity-rules.md#missing-ambiguous-and-real-values).</summary>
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

    /// <summary>Age at every dated event against the role constraints; TEMPORALLY_PLAUSIBLE is never support.</summary>
    /// <param name="hint">False leaves out the advisory AGE_IMPLAUSIBLE_AT_DOCUMENT (a pair a hard conflict decides).</param>
    public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool hint = true) =>
        TemporalEvidence(s, p, news, hint, hint ? PairTexts.Read(s, p, news) : null);

    /// <param name="texts">Needed only with <paramref name="hint"/>.</param>
    internal static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool hint, PairTexts? texts)
    {
        const EvidenceGroup g = EvidenceGroup.TemporalRole;
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob) return null;
        var events = p.Roles.Select(r => r.From).OfType<PartialDate>().ToList();
        events.AddRange(news.Select(n => n.PublishedOn).OfType<PartialDate>());
        if (TemporalConsistency.RoleConflict(dob, p) is { } hard)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, hard);
        // Advisory: never concludes; stage 3 gives row 1, or records it beside row 2.
        if (hint && TemporalConsistency.ImplausibleAgeAtDocument(s, p, news, texts!) is { } d)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument,
                EvidenceNoteWords.AgeAtNewsItem(d),
                [news[d.Item - 1].SourceId(p.ProfileKey, d.Item - 1)]);
        if (hint && TemporalConsistency.ImplausibleAgeInNotes(s, p, texts!.Notes) is { } n)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument,
                EvidenceNoteWords.AgeInNotes(n),
                [NewsItem.NotesSourceId(p.ProfileKey)]);
        if (events.Count == 0) return null;
        var youngest = events.Min(d => dob.MaxAgeAt(d));
        var note = EvidenceNoteWords.YoungestAtEvent(youngest);
        return youngest >= TemporalConsistency.MinimumRoleAge
            ? new(g, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.TemporallyPlausible, note)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, null, note);
    }

    /// <summary>A different employer is never a conflict: people hold several roles.</summary>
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
        var overlaps = sameOrganization.Select(x => ComparePeriods(x.a, x.b)).ToList();
        if (overlaps.Contains(PeriodOverlap.Certain))
            return new(g, Direction.Support, ComparisonStatus.Exact, Strength.Medium, EvidenceDetails.SameOrganizationSamePeriod);
        return overlaps.Contains(PeriodOverlap.Possible)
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

    private enum PeriodOverlap { None, Possible, Certain }

    private static PeriodOverlap ComparePeriods(Employment a, Employment b)
    {
        if (a.From is not { } aFrom || b.From is not { } bFrom) return PeriodOverlap.None;

        var aStart = DateBounds(aFrom);
        var bStart = DateBounds(bFrom);
        var aEnd = EndBounds(a.To);
        var bEnd = EndBounds(b.To);
        if (aStart.First > aEnd.Last || bStart.First > bEnd.Last) return PeriodOverlap.None;

        if (a.To is not null && b.To is not null
            && aStart.Last <= bEnd.First && bStart.Last <= aEnd.First)
            return PeriodOverlap.Certain;

        return aStart.First <= bEnd.Last && bStart.First <= aEnd.Last
            ? PeriodOverlap.Possible
            : PeriodOverlap.None;
    }

    private static (DateOnly First, DateOnly Last) DateBounds(PartialDate date) =>
        (date.EarliestDay, date.LatestDay);

    private static (DateOnly First, DateOnly Last) EndBounds(PartialDate? date) =>
        date is { } value ? DateBounds(value) : (DateOnly.MaxValue, DateOnly.MaxValue);

    /// <summary>A relative or related company agrees on the same name and the same canonical relation.</summary>
    /// <param name="seniorManagers">The same name is enough: the bank and the list name the post in their own words (負責人, Director).</param>
    public static Evidence? RelativeEvidence(EvidenceGroup g, IReadOnlyList<Relative> subject, IReadOnlyList<ProfileRelationship> profile, Strength strength,
        bool seniorManagers = false)
    {
        if (subject.Count == 0)
            return profile.Count > 0 ? new(g, Direction.Neutral, ComparisonStatus.SubjectMissing) : null;
        if (profile.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var same = subject.FirstOrDefault(a => profile.Any(b => (seniorManagers || CanonicalRelation(a.Relation) == CanonicalRelation(b.Relation))
            && NameComparison.CompareNames([a.Name], [b.Name]).Status == ComparisonStatus.Exact));
        return same is null ? new(g, Direction.Neutral, ComparisonStatus.Uncertain)
            : new(g, Direction.Support, ComparisonStatus.Exact, strength,
                seniorManagers ? EvidenceDetails.SameNamedSeniorManager : $"{EvidenceDetails.SameNamedRelative}:{CanonicalRelation(same.Relation)}");
    }

    private static string CanonicalRelation(string raw) => ProfileRelations.Of(raw);

    /// <summary>Never a conflict, and never support without validity periods on both sides, which neither source supplies.</summary>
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

    /// <inheritdoc cref="IdentityParameters.DobToleranceYears"/>
    public const int DobToleranceYears = IdentityParameters.DobToleranceYears;

    /// <summary>Full birth dates this many years apart on the same month and day are no conflict (user, 2026-12-03).</summary>
    public static readonly IReadOnlyList<int> CalendarYearOffsets = [TaiwanIdentity.MinguoYearOffset];

    /// <summary>docs/domain/identity-rules.md#birth-date-tolerance.</summary>
    public static Evidence DateOfBirthEvidence(ScreenedSubject s, SourceProfile p)
    {
        const EvidenceGroup g = EvidenceGroup.DateOfBirth;
        if (s.DateOfBirth is not { } dob) return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var dobs = ProfileDatesOfBirth(p);
        if (dobs.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);

        if (AgreedPrecision(dob, dobs) is not { } precision)
            return WithinToleranceEvidence(dob, dobs) ?? CalendarYearPatternEvidence(dob, dobs) ?? DobConflictEvidence(dob, dobs);
        var status = precision == DatePrecision.Day ? ComparisonStatus.Exact : ComparisonStatus.Partial;
        // Scattered DOBs are source ambiguity: agreeing with one of them is never support (never stage 3 row 4).
        if (AreScattered(dobs))
            return new(g, Direction.Neutral, status, Strength.None, Findings.ProfileMultipleDob);
        return new(g, Direction.Support, status, SupportStrength(precision),
            precision == DatePrecision.Year ? ReasonCodes.BirthYearMatchFullDateNotComparable : null);
    }

    private static Evidence? WithinToleranceEvidence(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        var near = profileDobs.Where(d => !dob.IsMoreThanYearsApart(d, DobToleranceYears)).OrderByDescending(d => d.Precision).ToList();
        if (near.Count == 0) return null;
        if (AreScattered(profileDobs))
            return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Partial, Strength.None, Findings.ProfileMultipleDob);
        var d = near[0];
        var apart = dob.Precision == DatePrecision.Day && d.Precision == DatePrecision.Day
            ? EvidenceNoteWords.DaysApart(Math.Abs(dob.LatestDay.DayNumber - d.LatestDay.DayNumber))
            : EvidenceNoteWords.BirthYearsApart(Math.Abs(dob.Year - d.Year));
        return new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance,
            EvidenceNoteWords.WithinTolerance(dob, d, apart, DobToleranceYears));
    }

    private static Evidence? CalendarYearPatternEvidence(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        if (dob.Precision != DatePrecision.Day || profileDobs.Where(d => d.Precision == DatePrecision.Day && d.Month == dob.Month && d.Day == dob.Day
            && CalendarYearOffsets.Contains(Math.Abs(d.Year - dob.Year))).OrderBy(d => d.Year).ToList() is not [var d, ..]) return null; // the earliest names the note
        return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern,
            EvidenceNoteWords.CalendarYearPattern(dob, d, Math.Abs(d.Year - dob.Year)));
    }

    private static Evidence DobConflictEvidence(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        var bothFullDates = dob.Precision == DatePrecision.Day && profileDobs.Any(d => d.Precision == DatePrecision.Day);
        return new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None,
            bothFullDates ? ReasonCodes.FullDobConflict : ReasonCodes.DobConflict);
    }

    internal static bool AreScattered(IReadOnlyList<PartialDate> dobs) =>
        dobs.Count >= IdentityParameters.ScatteredDobCount
        || dobs.Count > 1 && dobs.Max(d => d.Year) - dobs.Min(d => d.Year) > IdentityParameters.ScatteredDobSpanYears;

    internal static bool ProfileDatesScattered(SourceProfile p) => AreScattered(ProfileDatesOfBirth(p));

    internal static bool NotesBirthDiffers(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.NotesBirthDateConflict;

    internal static bool CalendarYearPattern(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.DobCalendarYearPattern;

    private static Strength SupportStrength(DatePrecision agreedPrecision) => agreedPrecision switch
    {
        DatePrecision.Day => Strength.High,
        DatePrecision.Month => Strength.Medium,
        _ => Strength.Low,
    };

    public static IReadOnlyList<PartialDate> ProfileDatesOfBirth(SourceProfile p) => WithoutCovered(p.DatesOfBirth);

    /// <summary>Drops a coarser date a more precise one covers (1970 next to 1970-05-01).</summary>
    internal static List<PartialDate> WithoutCovered(IEnumerable<PartialDate> dates)
    {
        var distinct = dates.Distinct().ToList();
        return distinct.Where(d => !distinct.Exists(x => x.Precision > d.Precision && d.AgreesWith(x))).ToList();
    }

    internal static DatePrecision? AgreedPrecision(PartialDate dob, IEnumerable<PartialDate> dates)
    {
        var agreeing = dates.Where(dob.AgreesWith).ToList();
        return agreeing.Count == 0 ? null : (DatePrecision)Math.Min((int)dob.Precision, (int)agreeing.Max(d => d.Precision));
    }

    private static ComparisonStatus Compare(bool subjectMissing, bool profileMissing, Func<bool> agrees) =>
        subjectMissing ? ComparisonStatus.SubjectMissing
        : profileMissing ? ComparisonStatus.ProfileMissing
        : agrees() ? ComparisonStatus.Exact : ComparisonStatus.Conflict;
}
