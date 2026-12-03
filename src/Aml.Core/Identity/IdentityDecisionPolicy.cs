using Aml.Core.NameStatistics;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>Identity decision: entity records, then hard conflicts, direct document agreement, direct name and birth agreement, and the stage 3 table.</summary>
public static class IdentityDecisionPolicy
{
    private const int StrongSupportMinimumCount = 2;

    // A DOB or Profile gender conflict never reaches stage 3: the gate closes it (HardConflictGate.Check).
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    // What attached news says that conflicts without concluding: the advisory implausible age at a dated document first
    // (a TEMPORAL_ROLE conflict reaching stage 3 is only that: a role-table one stops at the gate), then stated values.
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
        Decide(s, p, news is null ? [] : [news], asOf);

    /// <param name="news">Every news item attached to the Profile; what each states next to the name is read as described in <see cref="EvidenceBuilder.Build(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem})"/>.</param>
    /// <param name="asOf">The analysis date: a date after it is missing (<see cref="RealDates"/>); without it no future bound applies.</param>
    /// <param name="nameFrequency">The countries with name statistics and their numbers (<see cref="DirectNameBirthMatch"/>); <see cref="NameFrequencyPolicy.Default"/> when null.</param>
    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, NameFrequencyPolicy? nameFrequency = null)
    {
        var real = RealDates.Keep(s, p, news, asOf);
        var findings = real.Findings.ToList();
        if (HardConflictGate.SuspectDeathChronology(real.Profile)) findings.Add($"{Findings.FieldConflict}:{Findings.DateOfDeathField}");
        var texts = PairTexts.Read(real.Subject, real.Profile, real.News, asOf, findings);
        var result = Decide(real.Subject, real.Profile, real.News, texts, asOf, findings, nameFrequency ?? NameFrequencyPolicy.Default, DirectNameBirthMatch.SuppliedBirth.Of(s, p));
        return findings.Count == 0 ? result : result with { Findings = findings.Distinct().ToList() };
    }

    private static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, PairTexts texts, DateOnly? asOf, List<string> findings,
        NameFrequencyPolicy nameFrequency, DirectNameBirthMatch.SuppliedBirth supplied)
    {
        var ids = HardConflictGate.CompareNationalIds(s, p);
        var e = EvidenceBuilder.Build(s, p, news, texts, ids, findings);
        if (!IsPersonRecord(p))
            return EntityDecision(s, p, new Dictionary<EvidenceGroup, Evidence>(e));
        // The notes' far birth date is the last gate rule: the evidence carries it only where no other gate rule fires.
        if ((HardConflictGate.Check(s, p, e, news, texts.Stated, ids, asOf) ?? (NotesBirthDiffers(e) ? ReasonCodes.NotesBirthDateConflict : null)) is { } hard)
        {
            // A pair another rule decides carries no hint: the hint asks for a review that the hard conflict settles.
            if (e.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument)
            {
                var without = new Dictionary<EvidenceGroup, Evidence>(e);
                if (EvidenceBuilder.TemporalEvidence(s, p, news, hint: false) is { } plain) without[EvidenceGroup.TemporalRole] = plain;
                else without.Remove(EvidenceGroup.TemporalRole);
                e = without;
            }
            return HardConflictDecision(e, p, hard, ids.Suspect);
        }

        if (HardConflictGate.SuspectDeathDate(p) || !s.IsEntity && HardConflictGate.DeathFlagContradictsDate(p))
            return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.SourceQualityDowngrade]);

        if (ids.Suspect && e[EvidenceGroup.Document].Status != ComparisonStatus.Conflict)
            return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.SourceQualityDowngrade]);

        List<string> blockedBy = [];
        if (!s.IsEntity && DirectDocumentMatch.Holds(s, p, e, hardConflict: null, reasonCodes: []))
        {
            // Strong counter-evidence the rules record without a conflict status keeps the pair on stage 3, said in its codes.
            blockedBy = DirectDocumentMatch.Against(e, DirectDocumentMatch.RecordedWhateverSupport(s, p, e, news, texts));
            if (blockedBy.Count == 0)
                return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);
        }

        // Without a document: the name, the one full birth date, gender and a nationality with name statistics, for a name not common there.
        var nameBirth = DirectNameBirthMatch.Read(s, p, e, news, texts, nameFrequency, supplied);
        // The numbers it used are the NAME evidence's note, as a native-name conflict's words are; the reason code stays bare.
        if (nameBirth is not null) e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Name] = e[EvidenceGroup.Name] with { Note = nameBirth.Note } };
        if (nameBirth is { Match: true })
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectNameBirthMatch.Reason]);

        var deathFirst = HardConflictGate.DeathBeforeAccountOpening(s, p, e); // no gate rule fires: checked above
        var (row, decision, code) = Stage3(e, deathFirst);
        var reasons = new List<string> { code };
        if (ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e[EvidenceGroup.Name])) reasons.Add(ReasonCodes.NativeNameConflict);
        if (CalendarYearPattern(e)) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (deathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Select(g => e.GetValueOrDefault(g)).Where(v => v?.Status == ComparisonStatus.Conflict).Select(v => v!.Detail!));
        reasons.AddRange(blockedBy.Where(c => !reasons.Contains(c)));
        if (reasons.Contains(ReasonCodes.NotesBirthDateConflict)
            && HardConflictGate.StatedBirthInNotes(s, p, e, news, texts, whateverSupport: true) is { } born)
            // The blocking notes birth date (beside HIGH or UNIQUE support, never concluding) is shown where the rule shows
            // it without support, after stage 3 has decided.
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.DateOfBirth] = EvidenceBuilder.WithNotesBirth(e[EvidenceGroup.DateOfBirth], s, born) };
        if (NoBilateralDirectIdentifier(s, p)) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (nameBirth is { Match: false }) reasons.Add(DirectNameBirthMatch.CommonName);
        return new IdentityResult(e, null, row, decision, reasons);
    }

    /// <summary>The DATE_OF_BIRTH evidence carries NOTES_BIRTH_DATE_CONFLICT (<see cref="HardConflictGate.StatedBirthInNotes"/>).</summary>
    internal static bool NotesBirthDiffers(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.NotesBirthDateConflict;

    /// <summary>The DATE_OF_BIRTH evidence carries DOB_CALENDAR_YEAR_PATTERN (EvidenceBuilder.DateOfBirthEvidence).</summary>
    internal static bool CalendarYearPattern(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.DobCalendarYearPattern;

    internal static bool IsPersonRecord(SourceProfile p) => p.RecordType.Equals("Person", StringComparison.OrdinalIgnoreCase);

    private static IdentityResult HardConflictDecision(IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, string hard, bool suspectNationalIds)
    {
        if (!HardConflictGate.ValidatedReasonCodes.Contains(hard)) return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard]);
        // Suspect national IDs hold the notes' birth date too, as they hold a pair no gate rule decides.
        if ((hard is ReasonCodes.NationalIdConflict or ReasonCodes.NotesBirthDateConflict && suspectNationalIds) || HardConflictGate.SourceQualityConcern(p, e, hard))
            return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard, ReasonCodes.SourceQualityDowngrade]);
        // The notes' birth date concludes: its note says so in place of the request to review.
        var concluded = hard != ReasonCodes.NotesBirthDateConflict ? e
            : new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.DateOfBirth] = EvidenceBuilder.NotesBirthConcluded(e[EvidenceGroup.DateOfBirth]) };
        return new IdentityResult(concluded, hard, null, IdentityDecision.NoMatch, [hard]);
    }

    /// <summary>
    /// Entity evidence groups: a registration number with its jurisdiction, or an IMO number for a vessel. The same key on
    /// both sides is UNIQUE support (PROBABLE_MATCH, externally REVIEW); a different number under the same key is a conflict.
    /// A natural-person subject is never compared with an entity record. Nothing here is automatic MATCH or NO_MATCH.
    /// ponytail: entity groups pending validation with an entity Golden Case (system-overview.md, excluded for Phase 1).
    /// </summary>
    private static IdentityResult EntityDecision(ScreenedSubject s, SourceProfile p, Dictionary<EvidenceGroup, Evidence> e)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        if (!s.IsEntity) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        var subject = SubjectEntityIdentifiers(s);
        var profile = (p.Documents ?? []).Where(IsEntityIdentifier).ToList();
        var comparable = subject.SelectMany(a => profile.Where(b => EvidenceBuilder.AreComparable(a, b)), (a, b) => (a, b)).ToList();
        if (comparable.Count == 0)
        {
            e[g] = new(g, Direction.Neutral, subject.Count == 0 ? ComparisonStatus.SubjectMissing : profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain);
            // A senior manager of the same name on both sides is partial support: a person still decides, but sooner.
            return e.GetValueOrDefault(EvidenceGroup.Relationship)?.Detail == EvidenceDetails.SameNamedSeniorManager
                ? new IdentityResult(e, null, Stage3Rows.PartialSupport, IdentityDecision.Review, [ReasonCodes.EntitySeniorManagerAgreement])
                : new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        }
        if (comparable.Any(x => DocumentNumbers.ComparableKey(x.a.Number, x.a.Type) == DocumentNumbers.ComparableKey(x.b.Number, x.b.Type)))
        {
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique);
            return new IdentityResult(e, null, Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, [ReasonCodes.EntityIdentifierAgreement]);
        }
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return new IdentityResult(e, null, Stage3Rows.Conflict, IdentityDecision.Review, [ReasonCodes.EntityIdentifierConflict]);
    }

    private static List<Document> SubjectEntityIdentifiers(ScreenedSubject s) =>
        new[] { s.Document, TaxRegistration(s) }.OfType<Document>().Where(IsEntityIdentifier).ToList();

    private static Document? TaxRegistration(ScreenedSubject s) =>
        s.TaxId is { State: ValueState.Present, Value: { } tax } ? new Document("REGISTRATION_NUMBER", tax, "TW") : null;

    /// <summary>
    /// The documents the list search looks the subject up by (identity-adjudication.md#the-list-search-of-a-case): its
    /// document and, for a legal person, its tax registration number read as the entity decision reads it (REGISTRATION_NUMBER, TW).
    /// </summary>
    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? TaxRegistration(s) : null }.OfType<Document>()];

    private static bool IsEntityIdentifier(Document d) => DocumentNumbers.IsEntityType(d.Type);

    /// <summary>
    /// Contrastive explanation: the same document type and a full DOB, each assumed to agree and to conflict. An agreeing
    /// full DOB re-runs the whole decision (<see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?)"/>,
    /// stage 1 checks and both direct matches included) on the pair given that date (<see cref="AssumedBirth"/>); a
    /// conflicting one is the stage 1 rule; a document assumption re-runs stage 3 only. An agreeing document under which
    /// the direct document match would hold (<see cref="DirectDocumentMatch"/>) is that MATCH instead of a row; a conflicting
    /// one beside a valid customer national ID assumes a valid number differing by at least three positions and
    /// consistent with the Profile gender, where the gate would consider NATIONAL_ID_CONFLICT. A number already
    /// present on the Profile rules that out. Outcomes on the current row are left out. Empty outside rows 3 to 6
    /// (which also leaves out hard conflicts and non-Person records) and for Profiles with scattered DOBs.
    /// </summary>
    /// <param name="news">Every news item attached to the Profile, as given to <see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem})"/>.</param>
    /// <param name="nameFrequency">As given to <see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?)"/>.</param>
    public static IReadOnlyList<WouldChangeIf> Contrast(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null,
        NameFrequencyPolicy? nameFrequency = null)
    {
        if (r.Stage3Row is not (Stage3Rows.StrongSupport or Stage3Rows.ConsistentAtPrecision or Stage3Rows.PartialSupport or Stage3Rows.NoSupport)) return [];
        if (r.Evidence.ContainsKey(EvidenceGroup.EntityIdentifier)) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.Detail == Findings.ProfileMultipleDob) return [];

        var original = (Subject: s, Profile: p);
        var real = RealDates.Keep(s, p, news, asOf);
        s = real.Subject;
        p = real.Profile;
        // Scattered DOBs give no contrast also when one fits the calendar pattern (its code then stands for the DOB evidence).
        if (EvidenceBuilder.AreScattered(EvidenceBuilder.ProfileDatesOfBirth(p))) return [];
        var ids = HardConflictGate.CompareNationalIds(s, p);
        var result = new List<WouldChangeIf>();
        foreach (var (evidence, assumption, label) in Assumptions(dob))
        {
            // A conflicting full DOB is the validated stage 1 rule, not a stage 3 row.
            if (evidence is { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Conflict })
            {
                result.Add(new(evidence.Group, assumption, null, IdentityDecision.NoMatch, evidence.Detail!, $"若{label}：身分判斷為第一階段硬衝突 {evidence.Detail}"));
                continue;
            }
            var e = new Dictionary<EvidenceGroup, Evidence>(r.Evidence) { [evidence.Group] = evidence };
            if (evidence is { Group: EvidenceGroup.Document, Direction: Direction.Conflict })
            {
                if (ids.SharesNumber) continue;
                if (HardConflictGate.NationalIdConflictWouldApply(s, p))
                {
                    const string far = "若有效身分證字號至少三個字元不同且與名單性別不矛盾";
                    var downgraded = HardConflictGate.SourceQualityConcern(p, e, ReasonCodes.NationalIdConflict);
                    result.Add(new(evidence.Group, assumption, null, downgraded ? IdentityDecision.Review : IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict,
                        downgraded ? $"{far}：第一階段硬衝突 {ReasonCodes.NationalIdConflict}，因來源品質降級仍需覆核"
                            : $"{far}：身分判斷為第一階段硬衝突 {ReasonCodes.NationalIdConflict}"));
                    continue;
                }
            }
            if (evidence is { Group: EvidenceGroup.Document, Direction: Direction.Support })
            {
                if (s.Document is { } own && HardConflictGate.CompareNationalIds(s, p with { Documents = [.. p.Documents ?? [], own] }).Suspect)
                {
                    result.Add(new(evidence.Group, assumption, null, IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade,
                        $"若{label}：因來源品質降級仍需覆核 {ReasonCodes.SourceQualityDowngrade}"));
                    continue;
                }
                if (DirectMatchWould(r, s, p, real.News, e, asOf))
                {
                    result.Add(new(evidence.Group, assumption, null, IdentityDecision.Match, DirectDocumentMatch.Reason,
                        $"若{label}：身分判斷為證件直接相符 {DirectDocumentMatch.Reason}（MATCH）"));
                    continue;
                }
            }
            // An agreeing full birth date is what Decide gives once the date is supplied: the whole decision is re-run on the
            // pair with that date, stage 1 checks and both direct matches included, and reported only when it differs.
            if (evidence is { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Support })
            {
                var (customer, profile) = AssumedBirth(original.Subject, original.Profile);
                var would = Decide(customer, profile, news, asOf, nameFrequency);
                if ((would.Decision, would.Stage3Row) != (r.Decision, r.Stage3Row))
                    result.Add(new(evidence.Group, assumption, would.Stage3Row, would.Decision, would.ReasonCodes[0], Describe(label, would)));
                continue;
            }
            var (row, decision, code) = Stage3(e);
            if (row != r.Stage3Row)
                result.Add(new(evidence.Group, assumption, row, decision, code, $"若{label}：身分判斷移至第三階段第 {row} 列 {code}"));
        }
        return result;
    }

    // Stands in for a birth date neither side holds in full: the first of the year (and month) one side gives, else any
    // real date, since the assumption is that both agree.
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, 1);

    /// <summary>
    /// The pair as supplied, with an agreeing full birth date: a customer with a full date gives it to the Profile (which
    /// then holds that date alone); else the customer is given the Profile's one full date, the Profile's other dates
    /// kept; else both are given a stand-in.
    /// </summary>
    private static (ScreenedSubject Customer, SourceProfile Profile) AssumedBirth(ScreenedSubject s, SourceProfile p)
    {
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return (s, p with { DatesOfBirth = [own] });
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return (s with { DateOfBirth = one }, p);
        var stand = (s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null)) is { Year: var y } partial && y > 0
            ? new PartialDate(y, partial.Month ?? 1, 1) : AnyFullBirthDate;
        return (s with { DateOfBirth = stand }, p with { DatesOfBirth = [stand] });
    }

    private static string Describe(string label, IdentityResult would) => would switch
    {
        { Decision: IdentityDecision.Match } when DirectNameBirthMatch.Decided(would.ReasonCodes) =>
            $"若{label}：身分判斷為姓名與出生日期直接相符 {DirectNameBirthMatch.Reason}（MATCH）",
        { Decision: IdentityDecision.Match } => $"若{label}：身分判斷為證件直接相符 {would.ReasonCodes[0]}（MATCH）",
        { Stage3Row: { } row } => $"若{label}：身分判斷移至第三階段第 {row} 列 {would.ReasonCodes[0]}",
        { HardConflict: { } hard, Decision: IdentityDecision.NoMatch } => $"若{label}：身分判斷為第一階段硬衝突 {hard}",
        _ => $"若{label}：仍需覆核 {would.ReasonCodes[0]}",
    };

    /// <summary>The direct document match on the pair's evidence with an agreeing document assumed: everything but the document itself.</summary>
    private static bool DirectMatchWould(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyDictionary<EvidenceGroup, Evidence> e, DateOnly? asOf) =>
        !s.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(p, e, r.HardConflict, r.ReasonCodes)
        && DirectDocumentMatch.Against(e, r.ReasonCodes.Concat(DirectDocumentMatch.RecordedWhateverSupport(s, p, e, news, PairTexts.Read(s, p, news, asOf)))).Count == 0;

    private static List<(Evidence Evidence, Assumption Assumption, string Label)> Assumptions(Evidence? dob)
    {
        var assumptions = new List<(Evidence Evidence, Assumption Assumption, string Label)>
        {
            (new(EvidenceGroup.Document, Direction.Support, ComparisonStatus.Exact, Strength.Unique), Assumption.Agree, "同類證件相符"),
            (new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict), Assumption.Conflict, "同類證件不符"),
        };
        if (dob?.Status != ComparisonStatus.Exact)
        {
            assumptions.Add((new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High), Assumption.Agree, "完整出生日期相符"));
            assumptions.Add((new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.FullDobConflict), Assumption.Conflict,
                $"完整出生日期相差逾 {EvidenceBuilder.DobToleranceYears} 年"));
        }
        return assumptions;
    }

    /// <param name="deathFirst">DEATH_BEFORE_ACCOUNT_OPENING holds (<see cref="HardConflictGate.DeathBeforeAccountOpening"/>). The
    /// contrast leaves it false: each of its assumptions is HIGH or UNIQUE support or a conflict, under which it never holds.</param>
    private static (int, IdentityDecision, string) Stage3(IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool deathFirst = false)
    {
        ComparisonStatus StatusOf(EvidenceGroup g) => e.GetValueOrDefault(g)?.Status ?? ComparisonStatus.ProfileMissing;
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        // Every DOB, document, stated-age and news birth date conflict carries its code.
        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);
        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict)
            return (Stage3Rows.Conflict, IdentityDecision.Review, conflict.Detail!);

        // An agreeing document outranks what news states next to a name: that conflict is recorded beside row 2.
        if (supports.Any(v => v.Strength == Strength.Unique))
            return (Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement);

        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated)
            return (Stage3Rows.Conflict, IdentityDecision.Review, stated.Detail!);

        // Opposite genders in the Profile's own field never reach here (the gate's GENDER_CONFLICT); a gender attached news
        // states for the Profile person that differs from the customer's rules out rows 3 and 4 without concluding.
        var oppositeGenders = e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict;
        // Chinese-character names that differ under agreeing romanised names rule out rows 3 and 4 as a stated gender does.
        // So does a death before the account was opened. (A far birth date the Profile notes state is a gate rule.)
        var recordedConflict = NativeNames.In(e.GetValueOrDefault(EvidenceGroup.Name)) || deathFirst;
        if (!oppositeGenders && !recordedConflict && supports.Any(v => v.Strength == Strength.High) && supports.Length >= StrongSupportMinimumCount)
            return (Stage3Rows.StrongSupport, IdentityDecision.ProbableMatch, ReasonCodes.StrongSupportCombination);

        var prerequisitesAgree = StatusOf(EvidenceGroup.Name) == ComparisonStatus.Exact
            && StatusOf(EvidenceGroup.Gender) == ComparisonStatus.Exact
            && StatusOf(EvidenceGroup.Nationality) == ComparisonStatus.Exact;
        var dobAgrees = e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.IsSupport == true;
        var docOrEmploymentUnsettled = new[] { EvidenceGroup.Document, EvidenceGroup.Employment }
            .Select(g => e.GetValueOrDefault(g)).Any(IsUnsettled);
        if (prerequisitesAgree && !oppositeGenders && !recordedConflict && dobAgrees && !docOrEmploymentUnsettled)
            return (Stage3Rows.ConsistentAtPrecision, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision);

        return supports.Length > 0
            ? (Stage3Rows.PartialSupport, IdentityDecision.Review, ReasonCodes.PartialSupportOnly)
            : (Stage3Rows.NoSupport, IdentityDecision.Review, ReasonCodes.NoNonPrerequisiteSupport);
    }

    internal static bool IsUnsettled(Evidence? v) =>
        v?.Status is ComparisonStatus.Conflict or ComparisonStatus.Uncertain
        && v.Detail != EvidenceBuilder.NotComparable
        && v.Detail != EvidenceDetails.SameOrganizationPossiblePeriod;

    private static bool NoBilateralDirectIdentifier(ScreenedSubject s, SourceProfile p) =>
        !BothHaveFullDob(s, p) && !BothHaveComparableDocument(s, p);

    private static bool BothHaveFullDob(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth?.Precision == DatePrecision.Day && p.DatesOfBirth.Any(d => d.Precision == DatePrecision.Day);

    private static bool BothHaveComparableDocument(ScreenedSubject s, SourceProfile p) =>
        s.Document is { } d && (p.Documents ?? []).Any(x => EvidenceBuilder.AreComparable(x, d, person: true));
}
