using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Stage 1 hard conflict gate. Only a validated rule closes a pair as NO_MATCH; a pending rule still fires and records its
/// code, but the pair stays REVIEW. A Profile DOB more than <see cref="EvidenceBuilder.DobToleranceYears"/> years from the
/// customer's (FULL_DOB_CONFLICT, DOB_CONFLICT), and so is every birth date or age attached news or a received page states
/// for the person (STATED_DOB_CONFLICT), is validated by the user's decisions of 2026-11-27; a gender in the Profile's own
/// field opposite to the customer's (GENDER_CONFLICT) by the decision of 2026-11-28, with or without a DOB on either side;
/// a date of death more than two years before the customer's birth (DEATH_BEFORE_CUSTOMER_BIRTH) and two materially
/// different national IDs (NATIONAL_ID_CONFLICT) by the decision of 2026-12-01. Any other DOCUMENT_IDENTITY_CONFLICT is
/// pending and reaches REVIEW through stage 3 row 1. A far birth date the Profile notes state (<see cref="NotesBirthFacts"/>)
/// is no gate rule: a review note and a block on the direct matches.
/// </summary>
public static partial class HardConflictGate
{
    public static readonly IReadOnlySet<string> ValidatedReasonCodes = new HashSet<string>
        { ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.FullDobConflict, ReasonCodes.DobConflict, ReasonCodes.StatedDobConflict, ReasonCodes.GenderConflict,
          ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.NationalIdConflict };

    /// <summary>Minimum plausible age for an attributed adult role (<see cref="IdentityParameters.MinimumRoleAge"/>).</summary>
    public const int MinimumRoleAge = IdentityParameters.MinimumRoleAge;

    /// <summary>
    /// Source-quality concerns that downgrade a validated hard conflict (<paramref name="rule"/>) to REVIEW. For every rule:
    /// Profile values the reader could not parse, HIGH or UNIQUE support for the same pair, or a suspect date of the
    /// Profile's: a date of death the Profile's own DOB makes impossible (it precedes a Profile birth date) or dates of death
    /// that differ (AMBIGUOUS:Date of Death). A date after the analysis date (DATE_AFTER_ANALYSIS_DATE) is missing and no
    /// concern: it neither concludes nor blocks. Per rule:
    /// <list type="bullet">
    /// <item>impossible age, STATED_DOB_CONFLICT and no rule given (null): a suspect role date, that is a dated role without its
    /// organization, a role dated to the year only, or a role the Profile's own DOB makes just as impossible;</item>
    /// <item>a DOB conflict: scattered Profile DOBs instead, since the role dates say nothing about the birth date;</item>
    /// <item>death before birth: scattered Profile DOBs or a Profile marked not deceased;</item>
    /// <item>national IDs: <paramref name="suspectNationalIds"/>; opposite genders: nothing more.</item>
    /// </list>
    /// ponytail: criteria pending business approval; they only ever make the result more cautious.
    /// </summary>
    /// <param name="suspectNationalIds">The pair's national IDs are suspect (<see cref="NationalIds.Suspect"/>).</param>
    public static bool SourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, string? rule = null,
        bool suspectNationalIds = false) =>
        (rule switch
        {
            ReasonCodes.FullDobConflict or ReasonCodes.DobConflict => EvidenceBuilder.ProfileDatesScattered(p),
            ReasonCodes.DeathBeforeCustomerBirth => DeathFlagContradictsDate(p) || EvidenceBuilder.ProfileDatesScattered(p),
            // Rules that read no role date and no Profile DOB: only the concerns every rule shares, and suspect national IDs.
            ReasonCodes.GenderConflict => false,
            ReasonCodes.NationalIdConflict => suspectNationalIds,
            null or ReasonCodes.ImpossibleAgeAtReportedEvent or ReasonCodes.StatedDobConflict => SuspectRoleDate(p),
            // A pending rule never reaches here (IdentityDecisionPolicy holds it at REVIEW first): the same role-date concern.
            _ => SuspectRoleDate(p),
        })
        || SharedSourceQualityConcern(p, evidence);

    /// <summary>The concerns every rule shares (<see cref="SourceQualityConcern"/>): a suspect date of death, Profile values the reader could not parse, HIGH or UNIQUE support.</summary>
    internal static bool SharedSourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence) =>
        SuspectSourceRecord(p) || HasStrongSupport(evidence);

    /// <summary>The shared concerns about the Profile record itself: a suspect date of death, values the reader could not parse.</summary>
    internal static bool SuspectSourceRecord(SourceProfile p) =>
        SuspectDeathDate(p)
        || p.Findings.Any(f => f.StartsWith(Findings.Unparseable, StringComparison.Ordinal) && !SourceValues.IsAbsentValueFinding(f));

    /// <summary>HIGH or UNIQUE support agrees for the pair: it outranks what a text states and keeps a recorded rule from concluding.</summary>
    internal static bool HasStrongSupport(IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence) =>
        evidence?.Values.Any(v => v.IsSupport && v.Strength >= Strength.High) ?? false;

    internal static bool SuspectDeathChronology(SourceProfile p) =>
        p.DateOfDeath is { } death && p.DatesOfBirth.Any(b => Before(death, b));

    internal static bool SuspectDeathDate(SourceProfile p) =>
        SuspectDeathChronology(p) || p.Findings.Contains($"{Findings.Ambiguous}:{Findings.DateOfDeathField}");

    internal static bool DeathFlagContradictsDate(SourceProfile p) => p.Deceased == false && p.DateOfDeath is not null;

    private static bool SuspectRoleDate(SourceProfile p) => p.Roles.Any(r => r.From is { } from && IsSuspectRoleDate(p, r, from));

    private static bool IsSuspectRoleDate(SourceProfile p, ProfileRole role, PartialDate from) =>
        !SourceValues.IsOrganization(role.Organization)
        || from.Precision == DatePrecision.Year
        || p.DatesOfBirth.Any(d => d.MaxAgeAt(from) < MinimumRoleAge);

    /// <summary>
    /// The first rule that fires: death before birth, impossible age, the DOB conflict, the values the items of
    /// <paramref name="news"/> state next to the name (their stated readings), as compared in <paramref name="evidence"/> (<see cref="StatedConflict"/>),
    /// opposite genders (<see cref="GenderConflict"/>), materially different national IDs; then the pending impossible role,
    /// so a pending rule never hides a validated one. Opposite genders and the national IDs do not need a customer DOB.
    /// </summary>
    internal static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, NewsItem? news = null) =>
        Check(s, p, evidence, news is null ? [] : [news]);

    /// <summary>
    /// As <see cref="Check(ScreenedSubject, SourceProfile, IReadOnlyDictionary{EvidenceGroup, Evidence}?, NewsItem?)"/>, the
    /// stated values read across every news item of the Profile.
    /// </summary>
    internal static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news) =>
        Check(s, p, evidence, news, PairTexts.Of(PairTexts.ReadNews(p, news)), CompareNationalIds(s, p));

    /// <param name="texts">The pair's news readings, in the order of <paramref name="news"/> (<see cref="PairTexts"/>); its notes are not read here.</param>
    internal static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news,
        PairTexts texts, NationalIds ids, DateOnly? asOf = null)
    {
        var idConflict = ids.Conflict ? ReasonCodes.NationalIdConflict : null;
        if (s.DateOfBirth is not { } dob) return GenderConflict(s, p) ?? idConflict;
        if (!s.IsEntity && p.IsPersonRecord && p.DateOfDeath is { } death
            && Before(death, dob) && death.IsMoreThanYearsApart(dob, EvidenceBuilder.DobToleranceYears))
            return ReasonCodes.DeathBeforeCustomerBirth;
        var role = RoleConflict(dob, p);
        if (role == ReasonCodes.ImpossibleAgeAtReportedEvent) return role;
        // The pending impossible role comes after every validated rule: it never hides one (the briefing session's ruling, 2026-12-08).
        return EvidenceBuilder.DateOfBirthEvidence(s, p) is { Direction: Direction.Conflict, Detail: { } dobConflict } ? dobConflict
            : StatedConflict(s, dob, p, evidence, news, texts, asOf) ?? GenderConflict(s, p) ?? idConflict ?? role;
    }

    /// <summary>
    /// GENDER_CONFLICT (user, 2026-11-28): the customer's gender and the Profile's own gender field differ on a Person record.
    /// Missing on either side is no conflict; a gender stated next to the name in attached news or on a page never concludes
    /// (STATED_GENDER blocks rows 3 and 4 only). Checked after the date rules, before the national-ID rule and the pending impossible role.
    /// </summary>
    private static string? GenderConflict(ScreenedSubject s, SourceProfile p) =>
        SourceValues.ComparedGender(s.Gender) is { } g && SourceValues.ComparedGender(p.Gender) is { } h
        && g != h && p.IsPersonRecord ? ReasonCodes.GenderConflict : null;

    /// <summary>
    /// The Profile notes' time line (<see cref="NotesEvents"/>) read once for a pair where a notes rule can use it: the
    /// customer has a DOB, the Profile none of its own, notes and a Latin name form; else null. Notes such a pair's rules
    /// read that could not be read (<see cref="NotesEvents.Read"/> null: over <see cref="ProfileNotes.MaxCharacters"/>) are
    /// also null, and add <see cref="Findings.NotesUnparseable"/> to <paramref name="findings"/>: what they say is unknown, so
    /// the automatic MATCH paths that read them are blocked (<see cref="DirectDocumentMatch.StrongCounterEvidence"/>).
    /// </summary>
    internal static NotesEvents.Reading? ReadNotes(ScreenedSubject s, SourceProfile p, DateOnly? asOf = null, List<string>? findings = null)
    {
        if (!NotesRead(s, p)) return null;
        var reading = NotesEvents.Read(p.Notes!, LatinNames(p), asOf);
        if (reading is null) findings?.Add(Findings.NotesUnparseable);
        return reading;
    }

    // The pair's rules read the Profile notes: the customer has a DOB, the Profile none of its own, notes and a Latin name form.
    private static bool NotesRead(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth is not null && p.DatesOfBirth.Count == 0 && p.Notes is not null && LatinNames(p).Count > 0;

    private static List<string> LatinNames(SourceProfile p) => [.. p.Names.Where(n => n.Any(char.IsAsciiLetter))];

    /// <summary>
    /// What of the notes the pair's rules read could not be read (fail closed): UNPARSEABLE:ProfileNotes when the reading
    /// failed (<see cref="ReadNotes"/> wrote it to <paramref name="findings"/>), FIELD_TRUNCATED:ProfileNotes when the reader
    /// cut the notes at its limit; none when the rules do not read the notes. Each blocks the automatic MATCH paths
    /// (<see cref="DirectDocumentMatch.StrongCounterEvidence"/>): the unread part may state a far birth date.
    /// </summary>
    internal static List<string> NotesGaps(ScreenedSubject s, SourceProfile p, IReadOnlyCollection<string>? findings)
    {
        var gaps = new List<string>();
        if (!NotesRead(s, p)) return gaps;
        if (findings?.Contains(Findings.NotesUnparseable) == true) gaps.Add(Findings.NotesUnparseable);
        if (p.Findings.Contains(Findings.NotesTruncated)) gaps.Add(Findings.NotesTruncated);
        return gaps;
    }

    /// <summary>
    /// The facts of NOTES_BIRTH_DATE_CONFLICT, the Profile notes' own statement of the person's birth date: the record is a
    /// person and no gate rule, validated or pending, fires for the pair; no age or birth date attached news or a page states
    /// is compatible with the customer's (EXACT or PARTIAL); the Profile has no DOB of its own and a Latin name form; a
    /// narrative part states a birth date strictly for the person (<see cref="NotesEvents"/>); the notes state no age; every
    /// birth date any birth sentence of the notes holds, whatever its subject, is more than
    /// <see cref="EvidenceBuilder.DobToleranceYears"/> years from the customer's (a year by every day it can stand for); and no
    /// four-digit number anywhere in the notes is within that many years of the customer's birth year (a near date written
    /// without a birth word: b. 1980, 1980–). One near value anywhere keeps the pair open: it may be the person's. Notes not
    /// read (over <see cref="ProfileNotes.MaxCharacters"/>) give no code here; <see cref="NotesGaps"/> blocks the MATCH instead. The code concludes nothing (withdrawn 2026-12-04): it is a review note on the DATE_OF_BIRTH
    /// evidence and a reason code, and the direct matches read it as counter-evidence that blocks them.
    /// </summary>
    /// <param name="texts">The pair's notes and news, read once (<see cref="PairTexts"/>).</param>
    /// <param name="asOf">The analysis date the gate runs with: "no other gate rule fires" is the gate's own check, which drops a news birth date after it.</param>
    internal static NotesEvents.Event? StatedBirthInNotes(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence,
        IReadOnlyList<NewsItem> news, PairTexts texts, DateOnly? asOf) =>
        // A pair a gate rule speaks on (validated or pending) carries that rule's code alone.
        // Second guard: today redundant, as Decide already writes the code on the DATE_OF_BIRTH evidence that DirectDocumentMatch.Against reads.
        NotesBirthFacts(s, p, evidence, texts) is { } born && Check(s, p, evidence, news, texts, CompareNationalIds(s, p), asOf) is null ? born : null;

    /// <summary>The facts of <see cref="StatedBirthInNotes"/> but the gate's own check, for a caller that has run the gate and found no rule.</summary>
    internal static NotesEvents.Event? NotesBirthFacts(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, PairTexts texts)
    {
        // A company record has no birth.
        if (s.DateOfBirth is not { } dob || p.DatesOfBirth.Count > 0 || p.Notes is null
            || evidence.Values.Any(v => v.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate
                && v.Status is ComparisonStatus.Exact or ComparisonStatus.Partial)
            || !p.IsPersonRecord) return null;
        if (texts.Notes is not { PersonBirths.Count: > 0, StatesAge: false } r
            || r.Years.Any(y => Math.Abs(y - dob.Year) <= EvidenceBuilder.DobToleranceYears)) return null;
        bool Far(PartialDate d) => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears);
        // Second guard: today redundant, as the near-year check on r.Years above already returns null for a near date.
        return r.BirthDates.All(Far) && r.PersonBirths.All(b => Far(b.On)) ? r.PersonBirths[0] : null;
    }

    /// <summary>
    /// The facts of the recorded, non-concluding DEATH_BEFORE_ACCOUNT_OPENING (user, 2026-11-27: a note until real Cases
    /// measure it; no hard conflict): the screened customer (not a related party) has an account-opening date, and the record
    /// is a person whose date of death precedes it by every day either can stand for (<see cref="Before"/>). The caller asks
    /// only for a pair it has already found <see cref="Check(ScreenedSubject, SourceProfile, IReadOnlyDictionary{EvidenceGroup, Evidence}?, IReadOnlyList{NewsItem})"/>
    /// null for (DEATH_BEFORE_CUSTOMER_BIRTH then stands alone); stage 3 records it only without
    /// <see cref="HasStrongSupport"/>, the direct document match reads it whatever the support.
    /// </summary>
    internal static bool DeathBeforeAccountOpening(ScreenedSubject s, SourceProfile p) =>
        s is { Role: SubjectRole.Customer, IsEntity: false, AccountOpenedOn: { } opened } && p.DateOfDeath is { } death && Before(death, opened)
        && p.IsPersonRecord;

    /// <summary>
    /// The birth dates and the age at the report date that attached news or a received page states next to the name (user,
    /// 2026-11-27): when at least one was compared and every one compared is more than
    /// <see cref="EvidenceBuilder.DobToleranceYears"/> years from the customer's DOB (an age by the births it allows,
    /// <see cref="StatedAgeCheck"/>), STATED_DOB_CONFLICT. A value within two years, or one not comparable (no report date, an
    /// age at the event, no full customer DOB for an age), never closes. Nor does it when the Profile has a DOB of its own
    /// (reaching here, that DOB agrees with the customer's, within tolerance, or fits the calendar pattern
    /// DOB_CALENDAR_YEAR_PATTERN; the news may be about someone else), or when HIGH or UNIQUE
    /// support agrees (a document outranks the text). The far value must also be read next to a full name form
    /// (<see cref="StatedAges.IsFullForm"/>): a short alias may stand inside another person's name; what such an alias
    /// reads still blocks, but never concludes; so does an age or a birth date next to a mention that is not whole, and any
    /// value of a Profile with more name forms than the readers search. Every age read in
    /// every item counts together, in any order: a compatible age or a near birth date anywhere keeps the pair open
    /// (<see cref="StatedAgeCheck.Concludes"/>).
    /// </summary>
    private static string? StatedConflict(ScreenedSubject s, PartialDate dob, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news,
        PairTexts texts, DateOnly? asOf)
    {
        // An agreeing document (or any HIGH support) outranks what a text states next to a name, as in stage 3 row 2.
        if (evidence is null || p.DatesOfBirth.Count > 0 || HasStrongSupport(evidence)) return null;
        var compared = new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(evidence.GetValueOrDefault)
            .OfType<Evidence>().Where(v => v.Status is not (ComparisonStatus.Uncertain or ComparisonStatus.SubjectMissing)).ToList();
        bool FarDates(List<PartialDate> dates) => dates.Count > 0 && dates.TrueForAll(d => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears));
        // A news birth date is a CONFLICT whenever none agrees; it closes only when every one is more than two years off.
        bool Far(Evidence v) => v.Status == ComparisonStatus.Conflict && (v.Group != EvidenceGroup.StatedBirthDate || FarDates(NewsStatedCheck.StatedBirthDates(texts.Stated)));
        if (compared.Count == 0 || !compared.All(Far)) return null;
        // A reader that stopped at a bound (a name form or an occurrence left unsearched) may have missed a compatible value.
        if (!StatedAges.SearchesEveryName(p.Names) || !texts.News.All(r => r.ReadsCompletely)) return null;

        // Every age read, in any order: a compatible one anywhere keeps the pair open; only a certain far age or birth date
        // (next to a whole mention of a full form) closes it.
        if (StatedAgeCheck.HoldsOpen(s, news, texts.News)) return null;
        return StatedAgeCheck.Concludes(s, p, news, texts.News) || FarDates(NewsStatedCheck.FullFormBirthDates(texts.News, asOf))
            ? ReasonCodes.StatedDobConflict : null;
    }

    /// <summary>Impossible age, else impossible role, at a dated role start; both need the customer's DOB to the day.</summary>
    public static string? RoleConflict(PartialDate dob, SourceProfile p)
    {
        if (dob.Precision != DatePrecision.Day) return null;
        var roleStarts = p.Roles.Where(r => r.From is not null).Select(r => (Role: r, From: r.From!.Value)).ToList();
        if (roleStarts.Any(x => dob.MaxAgeAt(x.From) < MinimumRoleAge)) return ReasonCodes.ImpossibleAgeAtReportedEvent;
        if (roleStarts.Any(x => TaiwanIdentity.AdultOnlyTitles.Contains(x.Role.Title.Trim()) && dob.MaxAgeAt(x.From) < TaiwanIdentity.AdultAgeIn(x.From.Year)))
            return ReasonCodes.ImpossibleRoleAtReportedEvent;
        return null;
    }

    /// <summary>
    /// True only when every date <paramref name="a"/> can stand for precedes every date <paramref name="b"/> can. A comparison
    /// with a missing month or day is false (lifted operators), so an unknown part never orders two dates.
    /// </summary>
    public static bool Before(PartialDate a, PartialDate b) =>
        a.Year != b.Year ? a.Year < b.Year
        : a.Month != b.Month ? a.Month < b.Month
        : a.Day < b.Day;
}
