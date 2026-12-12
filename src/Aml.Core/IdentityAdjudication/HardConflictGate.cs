using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication;

/// <summary>docs/domain/identity-rules.md#hard-conflict-gate: a pending rule fires and records its code, but the pair stays REVIEW.</summary>
public static partial class HardConflictGate
{
    public static readonly IReadOnlySet<string> ValidatedReasonCodes = new HashSet<string>
        { ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.FullDobConflict, ReasonCodes.DobConflict, ReasonCodes.StatedDobConflict, ReasonCodes.GenderConflict,
          ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.NationalIdConflict };

    public const int MinimumRoleAge = IdentityParameters.MinimumRoleAge;

    /// <summary>docs/domain/identity-rules.md#source-quality-downgrade. ponytail: criteria pending business approval; they only make the result more cautious.</summary>
    public static bool SourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, string? rule = null,
        bool suspectNationalIds = false) =>
        (rule switch
        {
            ReasonCodes.FullDobConflict or ReasonCodes.DobConflict => EvidenceBuilder.ProfileDatesScattered(p),
            ReasonCodes.DeathBeforeCustomerBirth => DeathFlagContradictsDate(p) || EvidenceBuilder.ProfileDatesScattered(p),
            ReasonCodes.GenderConflict => false,
            ReasonCodes.NationalIdConflict => suspectNationalIds,
            null or ReasonCodes.ImpossibleAgeAtReportedEvent or ReasonCodes.StatedDobConflict => SuspectRoleDate(p),
            // A pending rule never reaches here (Decision holds it at REVIEW first): the same role-date concern.
            _ => SuspectRoleDate(p),
        })
        || SharedSourceQualityConcern(p, evidence);

    internal static bool SharedSourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence) =>
        SuspectSourceRecord(p) || HasStrongSupport(evidence);

    internal static bool SuspectSourceRecord(SourceProfile p) =>
        SuspectDeathDate(p)
        || p.Findings.Any(f => f.StartsWith(Findings.Unparseable, StringComparison.Ordinal) && !SourceValues.IsAbsentValueFinding(f));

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

    /// <summary>The first rule that fires, in the gate's order; the pending impossible role last, so it never hides a validated one.</summary>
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
        return EvidenceBuilder.DateOfBirthEvidence(s, p) is { Direction: Direction.Conflict, Detail: { } dobConflict } ? dobConflict
            : StatedConflict(s, dob, p, evidence, news, texts, asOf) ?? GenderConflict(s, p) ?? idConflict ?? role;
    }

    internal static IdentityResult Decision(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, string hard)
    {
        if (!ValidatedReasonCodes.Contains(hard)) return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard]);
        if (SourceQualityConcern(pair.Profile, e, hard, pair.Ids.Suspect))
            return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard, ReasonCodes.SourceQualityDowngrade]);
        return new IdentityResult(e, hard, null, IdentityDecision.NoMatch, [hard]);
    }

    /// <summary>docs/domain/identity-rules.md#opposite-genders (user, 2026-11-28).</summary>
    private static string? GenderConflict(ScreenedSubject s, SourceProfile p) =>
        SourceValues.ComparedGender(s.Gender) is { } g && SourceValues.ComparedGender(p.Gender) is { } h
        && g != h && p.IsPersonRecord ? ReasonCodes.GenderConflict : null;

    /// <summary>Null where no notes rule can use the notes; notes that cannot be read add <see cref="Findings.NotesUnparseable"/>, which blocks the MATCH paths.</summary>
    internal static NotesEvents.Reading? ReadNotes(ScreenedSubject s, SourceProfile p, DateOnly? asOf = null, List<string>? findings = null)
    {
        if (!NotesRead(s, p)) return null;
        var reading = NotesEvents.Read(p.Notes!, LatinNames(p), asOf);
        if (reading is null) findings?.Add(Findings.NotesUnparseable);
        return reading;
    }

    private static bool NotesRead(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth is not null && p.DatesOfBirth.Count == 0 && p.Notes is not null && LatinNames(p).Count > 0;

    private static List<string> LatinNames(SourceProfile p) => [.. p.Names.Where(n => n.Any(char.IsAsciiLetter))];

    /// <summary>Notes the rules read but could not read whole (fail closed): the unread part may state a far birth date.</summary>
    internal static List<string> NotesGaps(CandidatePair pair)
    {
        var gaps = new List<string>();
        if (!NotesRead(pair.Subject, pair.Profile)) return gaps;
        if (pair.Findings.Contains(Findings.NotesUnparseable)) gaps.Add(Findings.NotesUnparseable);
        if (pair.Profile.Findings.Contains(Findings.NotesTruncated)) gaps.Add(Findings.NotesTruncated);
        return gaps;
    }

    /// <summary>docs/domain/identity-rules.md#birth-date-stated-in-the-profile-notes; asked only once the gate found no rule.</summary>
    internal static NotesEvents.Event? NotesBirthFacts(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence)
    {
        var p = pair.Profile;
        if (pair.Subject.DateOfBirth is not { } dob || p.DatesOfBirth.Count > 0 || p.Notes is null
            || evidence.Values.Any(v => v.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate
                && v.Status is ComparisonStatus.Exact or ComparisonStatus.Partial)
            || !p.IsPersonRecord) return null;
        if (pair.Texts.Notes is not { PersonBirths.Count: > 0, StatesAge: false } r
            || r.Years.Any(y => Math.Abs(y - dob.Year) <= EvidenceBuilder.DobToleranceYears)) return null;
        bool Far(PartialDate d) => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears);
        // Redundant with the r.Years check for notes ProfileNotesReader built; the only check for a part whose text holds a date its Raw does not.
        return r.BirthDates.All(Far) && r.PersonBirths.All(b => Far(b.On)) ? r.PersonBirths[0] : null;
    }

    /// <summary>Recorded, never concluding (user, 2026-11-27: a note until real Cases measure it).</summary>
    internal static bool DeathBeforeAccountOpening(ScreenedSubject s, SourceProfile p) =>
        s is { Role: SubjectRole.Customer, IsEntity: false, AccountOpenedOn: { } opened } && p.DateOfDeath is { } death && Before(death, opened)
        && p.IsPersonRecord;

    /// <summary>docs/domain/identity-rules.md#two-year-conflict-on-stated-values (user, 2026-11-27): a short alias may stand inside another person's name.</summary>
    private static string? StatedConflict(ScreenedSubject s, PartialDate dob, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news,
        PairTexts texts, DateOnly? asOf)
    {
        // HIGH or UNIQUE support outranks what a text states next to a name (identity-rules.md#two-year-conflict-on-stated-values).
        if (evidence is null || p.DatesOfBirth.Count > 0 || HasStrongSupport(evidence)) return null;
        var compared = new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(evidence.GetValueOrDefault)
            .OfType<Evidence>().Where(v => v.Status is not (ComparisonStatus.Uncertain or ComparisonStatus.SubjectMissing)).ToList();
        bool FarDates(List<PartialDate> dates) => dates.Count > 0 && dates.TrueForAll(d => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears));
        // A news birth date is a CONFLICT whenever none agrees; it closes only when every one is more than two years off.
        bool Far(Evidence v) => v.Status == ComparisonStatus.Conflict && (v.Group != EvidenceGroup.StatedBirthDate || FarDates(NewsStatedCheck.StatedBirthDates(texts.Stated)));
        if (compared.Count == 0 || !compared.All(Far)) return null;
        // A reader that stopped at a bound (a name form or an occurrence left unsearched) may have missed a compatible value.
        if (!StatedAges.SearchesEveryName(p.Names) || !texts.News.All(r => r.ReadsCompletely)) return null;

        if (StatedAgeCheck.HoldsOpen(s, news, texts.News)) return null;
        return StatedAgeCheck.Concludes(s, p, news, texts.News) || FarDates(NewsStatedCheck.FullFormBirthDates(texts.News, asOf))
            ? ReasonCodes.StatedDobConflict : null;
    }

    public static string? RoleConflict(PartialDate dob, SourceProfile p)
    {
        if (dob.Precision != DatePrecision.Day) return null;
        var roleStarts = p.Roles.Where(r => r.From is not null).Select(r => (Role: r, From: r.From!.Value)).ToList();
        if (roleStarts.Any(x => dob.MaxAgeAt(x.From) < MinimumRoleAge)) return ReasonCodes.ImpossibleAgeAtReportedEvent;
        if (roleStarts.Any(x => TaiwanIdentity.AdultOnlyTitles.Contains(x.Role.Title.Trim()) && dob.MaxAgeAt(x.From) < TaiwanIdentity.AdultAgeIn(x.From.Year)))
            return ReasonCodes.ImpossibleRoleAtReportedEvent;
        return null;
    }

    /// <summary>A missing month or day compares false (lifted operators), so an unknown part never orders two dates.</summary>
    public static bool Before(PartialDate a, PartialDate b) =>
        a.Year != b.Year ? a.Year < b.Year
        : a.Month != b.Month ? a.Month < b.Month
        : a.Day < b.Day;
}
