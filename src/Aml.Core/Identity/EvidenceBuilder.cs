using System.Globalization;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

public static class EvidenceBuilder
{
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, NewsItem? news = null) => Build(s, p, news is null ? [] : [news]);

    /// <summary>
    /// With several news items: every item's report date is an event (<see cref="TemporalEvidence(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, bool)"/>);
    /// the stated age is read in each item at its own report date and combined (<see cref="StatedAgeCheck.Check(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, bool)"/>);
    /// the stated birth dates and genders of all items are taken together, as those of one item are.
    /// </summary>
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news)
    {
        var real = RealDates.Keep(s, p, news, asOf: null);
        return Build(real.Subject, real.Profile, real.News, PairTexts.Read(real.Subject, real.Profile, real.News),
            HardConflictGate.CompareNationalIds(real.Subject, real.Profile));
    }

    /// <param name="texts">The pair's notes and news, read once (<see cref="PairTexts"/>).</param>
    internal static IReadOnlyDictionary<EvidenceGroup, Evidence> Build(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news,
        PairTexts texts, HardConflictGate.NationalIds ids, List<string>? findings = null)
    {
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
        // What the texts state carries the items it rests on (Evidence.Sources), by the ids the explanation lists them by.
        var sources = NewsItem.SourceIds(p.ProfileKey, news);
        Add(StatedAgeCheck.Check(s, news, texts.News, findings, sources));
        Add(NewsStatedCheck.CheckBirthDate(s, p, texts.Stated, e[EvidenceGroup.DateOfBirth], sources));
        Add(NewsStatedCheck.CheckGender(s, p, texts.Stated, sources));
        // A far birth date the Profile notes state is a review note: IdentityDecisionPolicy writes it on the DATE_OF_BIRTH evidence.
        return e;
    }

    /// <summary>The DATE_OF_BIRTH evidence with NOTES_BIRTH_DATE_CONFLICT and the review note naming where the notes state the far birth date.</summary>
    internal static Evidence WithNotesBirth(Evidence dob, ScreenedSubject s, NotesEvents.Event born) => dob with
    {
        Detail = ReasonCodes.NotesBirthDateConflict,
        Note = $"{NotesHintPrefix}（{born.Location}）記載名單人物出生日期 {born.On}，附註所載出生日期都與客戶出生日期 {s.DateOfBirth} 相差逾 {DobToleranceYears} 年；未自動判定，請覆核",
    };

    /// <summary>A legal person against a firm named on a received page (WEB:&lt;pageId&gt;-F&lt;n&gt;): compared by the
    /// organisation name comparison (identity-adjudication.md#a-firm-named-on-a-received-page). A vendor organisation Profile is not.</summary>
    internal static bool IsPageFirmPair(ScreenedSubject s, SourceProfile p) => s.IsEntity && ProfileKeys.IsPageFirm(p.ProfileKey);

    /// <summary>
    /// The organisation name comparison as a NAME status: FULL is EXACT (ORG_NAME_FULL); STEM is PARTIAL, ORG_NAME_STEM, or
    /// ORG_NAME_STEM_SHORT for a stem under <see cref="OrganisationNameWords.ShortStemBelow"/> characters; DIFFERENT is
    /// PARTIAL without a detail; a side without a name is missing.
    /// </summary>
    internal static (ComparisonStatus Status, string? Detail) OrganisationName(IEnumerable<string> subject, IEnumerable<string> profile)
    {
        var (s, p) = (subject.ToList(), profile.ToList());
        if (!s.Any(n => OrganisationNames.Key(n) is not null)) return (ComparisonStatus.SubjectMissing, null);
        if (!p.Any(n => OrganisationNames.Key(n) is not null)) return (ComparisonStatus.ProfileMissing, null);
        return OrganisationNames.Compare(s, p) switch
        {
            (OrganisationNameAgreement.Full, _) => (ComparisonStatus.Exact, EvidenceDetails.OrgNameFull),
            (OrganisationNameAgreement.Stem, < OrganisationNameWords.ShortStemBelow) => (ComparisonStatus.Partial, EvidenceDetails.OrgNameStemShort),
            (OrganisationNameAgreement.Stem, _) => (ComparisonStatus.Partial, EvidenceDetails.OrgNameStem),
            _ => (ComparisonStatus.Partial, null),
        };
    }

    private static IEnumerable<Evidence> HitPrerequisites(ScreenedSubject s, SourceProfile p)
    {
        var pageFirm = IsPageFirmPair(s, p);
        var (nameStatus, nameDetail) = pageFirm ? OrganisationName(s.Names, p.Names) : NameComparison.CompareNames(s.Names, p.Names);
        var (subjectGender, profileGender) = (SourceValues.ComparedGender(s.Gender), SourceValues.ComparedGender(p.Gender));
        var gender = Compare(subjectGender is null, profileGender is null, () => subjectGender == profileGender);
        var subjectCountries = ComparedCountries(s.Nationalities);
        var profileCountries = ComparedCountries(p.Citizenship);
        var nationality = Compare(subjectCountries.Count == 0, profileCountries.Count == 0, () => subjectCountries.Overlaps(profileCountries));
        // The romanised names agree, the Chinese-character names differ: a signal beside the status, never a conflict status.
        var native = pageFirm ? null : NativeNames.Find(s.Names, p.Names, nameStatus, nameDetail);
        return
        [
            native is var (c, n)
                ? new(EvidenceGroup.Name, Direction.Prerequisite, nameStatus, Strength.None, nameDetail is null ? ReasonCodes.NativeNameConflict : $"{nameDetail}；{ReasonCodes.NativeNameConflict}",
                    $"羅馬拼音姓名相同，但中文姓名不同：客戶姓名「{c}」、名單 {p.ProfileKey} 姓名「{n}」；同音不同字可能是另一人，未自動判定，請覆核")
                : Prerequisite(EvidenceGroup.Name, nameStatus, nameDetail),
            Prerequisite(EvidenceGroup.Gender, gender, gender == ComparisonStatus.Conflict ? ReasonCodes.GenderConflict : null),
            Prerequisite(EvidenceGroup.Nationality, nationality),
        ];
    }

    internal static HashSet<string> ComparedCountries(IEnumerable<string> values) =>
        values.SelectMany(SourceValues.TypedCountries).ToHashSet(StringComparer.Ordinal);

    private static Evidence Prerequisite(EvidenceGroup g, ComparisonStatus status, string? detail = null) =>
        new(g, Direction.Prerequisite, status, Strength.None, detail);

    private static List<Relative> SubjectRelatives(ScreenedSubject s, bool isEntity) =>
        s.Relatives?.Where(r => r.IsEntity == isEntity).ToList() ?? [];

    /// <summary>Detail of a value present on both sides that cannot be compared (other document type or country, occupation category only).</summary>
    public const string NotComparable = EvidenceDetails.NotComparable;

    /// <summary>
    /// Two documents say something about identity only for the same type and a known, equal issuing country; an IMO number
    /// identifies a vessel whatever its flag. The person, entity and direct-identifier rules all use this one test.
    /// </summary>
    public static bool AreComparable(Document a, Document b) => AreComparable(a, b, person: false);

    internal static bool AreComparable(Document a, Document b, bool person) =>
        DocumentKeys.SameKind(a, b, person)
        && DocumentKeys.ComparableNumber(a, person) is not null && DocumentKeys.ComparableNumber(b, person) is not null;

    /// <summary>
    /// Comparable documents with equal numbers are unique support, different ones a conflict. For a person, equal numbers
    /// under a type not issued to one natural person (<see cref="DocumentNumbers.IsPersonUniqueType"/>) are LOW support
    /// SAME_IDENTIFIER_NATURE_UNCONFIRMED.
    /// </summary>
    public static Evidence DocumentEvidence(Document? subject, IReadOnlyList<Document> profile, bool person = true)
    {
        const EvidenceGroup g = EvidenceGroup.Document;
        if (subject is null || DocumentKeys.ComparableNumber(subject, person) is not { } key)
            return new(g, Direction.Neutral, ComparisonStatus.SubjectMissing);
        var identified = profile.Select(d => (Document: d, Key: DocumentKeys.ComparableNumber(d, person))).Where(d => d.Key is not null).ToList();
        if (identified.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);
        var comparable = identified.Where(d => DocumentKeys.SameKind(subject, d.Document, person)).ToList();
        if (comparable.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, NotComparable);
        if (comparable.All(d => d.Key != key))
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict);
        // For a person only a type issued to one natural person identifies; another agreeing number is the weakest support,
        // as an other identifier of unconfirmed nature is.
        return !person || DocumentNumbers.IsPersonUniqueType(subject.Type)
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique)
            : new(g, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed);
    }

    /// <summary>
    /// A labelled identifier that is not an identity document: the same number on both sides is LOW support (its nature is
    /// unconfirmed); a different number is never a conflict.
    /// </summary>
    public static Evidence? OtherIdentifierEvidence(string? subject, IReadOnlyList<OtherIdentifier> profile)
    {
        const EvidenceGroup g = EvidenceGroup.OtherIdentifier;
        if (subject is null) return profile.Count > 0 ? new(g, Direction.Neutral, ComparisonStatus.SubjectMissing) : null;
        if (profile.Count == 0) return new(g, Direction.Neutral, ComparisonStatus.ProfileMissing);
        return profile.Any(x => DocumentNumbers.Key(x.Number) == DocumentNumbers.Key(subject))
            ? new(g, Direction.Support, ComparisonStatus.Exact, Strength.Low, EvidenceDetails.SameIdentifierNatureUnconfirmed)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain);
    }

    /// <summary>
    /// Age at every dated event (role start, report date) against the approved role constraints. Plausible is recorded as
    /// TEMPORALLY_PLAUSIBLE and is never support; an impossible age or role carries the hard-conflict code.
    /// </summary>
    internal static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, NewsItem? news) => TemporalEvidence(s, p, news is null ? [] : [news]);

    /// <summary>The opening of the advisory hint's note when the Profile notes ground it (the explanation names that source).</summary>
    public const string NotesHintPrefix = "名單附註";

    /// <inheritdoc cref="TemporalEvidence(ScreenedSubject, SourceProfile, NewsItem?)"/>
    /// <param name="hint">False leaves out the advisory AGE_IMPLAUSIBLE_AT_DOCUMENT (a pair a hard conflict decides).</param>
    public static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool hint = true) =>
        TemporalEvidence(s, p, news, hint, hint ? PairTexts.Read(s, p, news) : null);

    /// <param name="texts">The pair's notes and news, read once (<see cref="PairTexts"/>); needed only with <paramref name="hint"/>.</param>
    internal static Evidence? TemporalEvidence(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, bool hint, PairTexts? texts)
    {
        const EvidenceGroup g = EvidenceGroup.TemporalRole;
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob) return null;
        var events = p.Roles.Select(r => r.From).OfType<PartialDate>().ToList();
        events.AddRange(news.Select(n => n.PublishedOn).OfType<PartialDate>());
        if (HardConflictGate.RoleConflict(dob, p) is { } hard)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, hard);
        // Advisory: a conflict that never concludes; stage 3 row 1 holds the pair at REVIEW for a reviewer to read it.
        // An attached item's header date first, then the Profile notes' earliest event.
        // Read from a text, so it carries the text it rests on: the item, or the Profile's notes.
        if (hint && HardConflictGate.ImplausibleAgeAtDocument(s, p, news, texts!) is { } d)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument,
                $"第 {d.Item} 則附加新聞（報導日期 {d.On}）稱名單人物為「{d.Role}」，當日客戶最多 {d.MaxAge} 歲；未自動判定，請覆核",
                [news[d.Item - 1].SourceId(p.ProfileKey, d.Item - 1)]);
        if (hint && HardConflictGate.ImplausibleAgeInNotes(s, p, texts!.Notes) is { } n)
            return new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.AgeImplausibleAtDocument,
                $"{NotesHintPrefix}（{n.Location}）記載名單人物「{n.Act}」於 {n.On}，" + (n.MaxAge < 0 ? "當時客戶尚未出生" : $"當時客戶最多 {n.MaxAge} 歲") + "；未自動判定，請覆核",
                [NewsItem.NotesSourceId(p.ProfileKey)]);
        if (events.Count == 0) return null;
        var youngest = events.Min(d => dob.MaxAgeAt(d));
        var note = $"最早事件時最多 {youngest} 歲";
        return youngest >= HardConflictGate.MinimumRoleAge
            ? new(g, Direction.Neutral, ComparisonStatus.Exact, Strength.None, ReasonCodes.TemporallyPlausible, note)
            : new(g, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, null, note);
    }

    /// <summary>
    /// Same organization supports identity only when both stated periods overlap under every reading of their dates.
    /// A possible overlap is neutral and does not resolve other employment comparisons.
    /// A different employer is never a conflict (people hold several roles). An organisation that is a placeholder
    /// (<see cref="SourceValues.IsOrganization"/>) is no employer on either side: it neither agrees nor differs.
    /// </summary>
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

    /// <summary>
    /// A relative or related company named on both sides with the same relation and an EXACT name is support.
    /// An undated relationship holds only as of the source capture date, so nothing is projected backwards.
    /// The people of a legal person are its senior managers: the bank and the list name the post in their own words
    /// (負責人, Director), so the same name is enough there and the detail says SAME_NAMED_SENIOR_MANAGER.
    /// </summary>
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

    // ponytail: relation names seen in DJ exports and bank data; extend as new labels appear.
    private static string CanonicalRelation(string raw) => raw.Trim().ToUpperInvariant() switch
    {
        "WIFE" or "HUSBAND" or "配偶" or "妻" or "夫" => "SPOUSE",
        "FATHER" or "MOTHER" or "父" or "母" or "父親" or "母親" => "PARENT",
        "SON" or "DAUGHTER" or "子" or "女" or "兒子" or "女兒" => "CHILD",
        "BROTHER" or "SISTER" or "兄弟" or "姊妹" => "SIBLING",
        var alreadyCanonicalOrUnseen => alreadyCanonicalOrUnseen,
    };

    /// <summary>
    /// Location differences are weak: never a conflict, never blocking, and never support without validity periods on
    /// both sides, which neither source supplies. The detail says whether the structured key matched, or the Jaccard.
    /// </summary>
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
            string.Create(CultureInfo.InvariantCulture, $"{EvidenceDetails.SoftDifference}（Jaccard {jaccard:0.00}，{similarity}）"));
    }

    /// <inheritdoc cref="IdentityParameters.DobToleranceYears"/>
    public const int DobToleranceYears = IdentityParameters.DobToleranceYears;

    /// <summary>
    /// Full birth dates exactly this many years apart with the same month and day are no conflict (DOB_CALENDAR_YEAR_PATTERN,
    /// neutral): a two-digit Minguo year read as a Western 19yy year (<see cref="TaiwanIdentity.MinguoYearOffset"/>) (user, 2026-12-03).
    /// </summary>
    public static readonly IReadOnlyList<int> CalendarYearOffsets = [TaiwanIdentity.MinguoYearOffset];

    /// <summary>
    /// The customer's DOB against the Profile's own DOBs: an agreeing value at its precision is support at that level; else a
    /// value within <see cref="DobToleranceYears"/> is LOW support DOB_AGREES_WITHIN_TOLERANCE; else a full value
    /// <see cref="CalendarYearOffsets"/> apart on the same month and day is neutral DOB_CALENDAR_YEAR_PATTERN; else every value
    /// is more than the tolerance apart, a conflict.
    /// </summary>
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

    // Agreement within tolerance is the weakest DOB support (LOW, as a birth year), whatever the precision; the note says how far apart.
    private static Evidence? WithinToleranceEvidence(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        var near = profileDobs.Where(d => !dob.IsMoreThanYearsApart(d, DobToleranceYears)).OrderByDescending(d => d.Precision).ToList();
        if (near.Count == 0) return null;
        if (AreScattered(profileDobs))
            return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Partial, Strength.None, Findings.ProfileMultipleDob);
        var d = near[0];
        var apart = dob.Precision == DatePrecision.Day && d.Precision == DatePrecision.Day
            ? $"相差 {Math.Abs(dob.LatestDay.DayNumber - d.LatestDay.DayNumber)} 天"
            : $"出生年相差 {Math.Abs(dob.Year - d.Year)} 年";
        return new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance,
            $"客戶 {dob}、名單 {d}，{apart}，未逾 {DobToleranceYears} 年，依出生日期容許規則視為相符");
    }

    // Full dates on both sides, same month and day, years exactly a calendar offset apart: neutral, never support, no conflict.
    private static Evidence? CalendarYearPatternEvidence(PartialDate dob, IReadOnlyList<PartialDate> profileDobs)
    {
        if (dob.Precision != DatePrecision.Day || profileDobs.Where(d => d.Precision == DatePrecision.Day && d.Month == dob.Month && d.Day == dob.Day
            && CalendarYearOffsets.Contains(Math.Abs(d.Year - dob.Year))).OrderBy(d => d.Year).ToList() is not [var d, ..]) return null; // the earliest names the note
        return new(EvidenceGroup.DateOfBirth, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, ReasonCodes.DobCalendarYearPattern,
            $"客戶 {dob}、名單 {d}，出生年恰相差 {Math.Abs(d.Year - dob.Year)} 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核");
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

    /// <summary>The Profile's own birth dates (<see cref="ProfileDatesOfBirth"/>) are scattered: source ambiguity, never support.</summary>
    internal static bool ProfileDatesScattered(SourceProfile p) => AreScattered(ProfileDatesOfBirth(p));

    private static Strength SupportStrength(DatePrecision agreedPrecision) => agreedPrecision switch
    {
        DatePrecision.Day => Strength.High,
        DatePrecision.Month => Strength.Medium,
        _ => Strength.Low,
    };

    /// <summary>The Profile's distinct DOBs without a coarser value a more precise one already covers (1970 next to 1970-05-01).</summary>
    public static IReadOnlyList<PartialDate> ProfileDatesOfBirth(SourceProfile p) => WithoutCovered(p.DatesOfBirth);

    /// <summary>The distinct dates without a coarser one a more precise one covers (1970 next to 1970-05-01).</summary>
    internal static List<PartialDate> WithoutCovered(IEnumerable<PartialDate> dates)
    {
        var distinct = dates.Distinct().ToList();
        return distinct.Where(d => !distinct.Exists(x => x.Precision > d.Precision && d.AgreesWith(x))).ToList();
    }

    /// <summary>The precision the customer's DOB agrees at with the most precise agreeing date (the coarser of the two); null when none agrees.</summary>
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
