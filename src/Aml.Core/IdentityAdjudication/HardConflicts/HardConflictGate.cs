using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.HardConflicts;

public static class HardConflictGate
{
    public static readonly IReadOnlySet<string> ValidatedReasonCodes = new HashSet<string>
        { ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.FullDobConflict, ReasonCodes.DobConflict, ReasonCodes.StatedDobConflict, ReasonCodes.GenderConflict,
          ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.NationalIdConflict };

    public static bool SourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, string? rule = null) =>
        (rule switch
        {
            ReasonCodes.FullDobConflict or ReasonCodes.DobConflict => EvidenceBuilder.ProfileDatesScattered(p),
            ReasonCodes.DeathBeforeCustomerBirth => DeathFlagContradictsDate(p) || EvidenceBuilder.ProfileDatesScattered(p),
            ReasonCodes.GenderConflict or ReasonCodes.NationalIdConflict => false,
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

    internal static bool SuspectDeathDate(SourceProfile p) =>
        RealDates.SuspectDeathChronology(p) || p.Findings.Contains($"{Findings.Ambiguous}:{Findings.DateOfDeathField}");

    internal static bool DeathFlagContradictsDate(SourceProfile p) => p.Deceased == false && p.DateOfDeath is not null;

    private static bool SuspectRoleDate(SourceProfile p) => p.Roles.Any(r => r.From is { } from && IsSuspectRoleDate(p, r, from));

    private static bool IsSuspectRoleDate(SourceProfile p, ProfileRole role, PartialDate from) =>
        !SourceValues.IsOrganization(role.Organization)
        || from.Precision == DatePrecision.Year
        || p.DatesOfBirth.Any(d => d.MaxAgeAt(from) < TemporalConsistency.MinimumRoleAge);

    internal static string? Check(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence)
    {
        var (s, p) = (pair.Subject, pair.Profile);
        var idConflict = pair.Ids.Conflict ? ReasonCodes.NationalIdConflict : null;
        if (s.DateOfBirth is not { } dob) return GenderConflict(pair) ?? idConflict;
        if (!s.IsEntity && p.IsPersonRecord && p.DateOfDeath is { } death
            && RealDates.Before(death, dob) && death.IsMoreThanYearsApart(dob, EvidenceBuilder.DobToleranceYears))
            return ReasonCodes.DeathBeforeCustomerBirth;
        var role = TemporalConsistency.RoleConflict(dob, p);
        if (role == ReasonCodes.ImpossibleAgeAtReportedEvent) return role;
        return EvidenceBuilder.DateOfBirthEvidence(s, p) is { Direction: Direction.Conflict, Detail: { } dobConflict } ? dobConflict
            : StatedConflict(pair, dob, evidence) ?? GenderConflict(pair) ?? idConflict ?? role;
    }

    internal static IdentityResult Decision(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, string hard)
    {
        if (!ValidatedReasonCodes.Contains(hard)) return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard]);
        if (hard == ReasonCodes.NationalIdConflict && pair.Ids.Suspect || SourceQualityConcern(pair.Profile, e, hard))
            return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard, ReasonCodes.SourceQualityDowngrade]);
        return new IdentityResult(e, hard, null, IdentityDecision.NoMatch, [hard]);
    }

    private static string? GenderConflict(CandidatePair pair) =>
        SourceValues.ComparedGender(pair.Subject.Gender) is { } g && SourceValues.ComparedGender(pair.Profile.Gender) is { } h
        && g != h && pair.Profile.IsPersonRecord ? ReasonCodes.GenderConflict : null;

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
        return r.BirthDates.All(Far) && r.PersonBirths.All(b => Far(b.On)) ? r.PersonBirths[0] : null;
    }

    internal static bool DeathBeforeAccountOpening(ScreenedSubject s, SourceProfile p) =>
        s is { Role: SubjectRole.Customer, IsEntity: false, AccountOpenedOn: { } opened } && p.DateOfDeath is { } death && RealDates.Before(death, opened)
        && p.IsPersonRecord;

    internal static List<string> RecordedReasons(ScreenedSubject s, SourceProfile p) =>
        DeathBeforeAccountOpening(s, p) ? [ReasonCodes.DeathBeforeAccountOpening] : [];

    private static string? StatedConflict(CandidatePair pair, PartialDate dob, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence)
    {
        var (s, p, news) = (pair.Subject, pair.Profile, pair.Texts.News);
        if (evidence is null || p.DatesOfBirth.Count > 0 || HasStrongSupport(evidence)) return null;
        var compared = new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(evidence.GetValueOrDefault)
            .OfType<Evidence>().Where(v => v.Status is not (ComparisonStatus.Uncertain or ComparisonStatus.SubjectMissing)).ToList();
        bool FarDates(List<PartialDate> dates) => dates.Count > 0 && dates.TrueForAll(d => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears));
        bool Far(Evidence v) => v.Status == ComparisonStatus.Conflict && (v.Group != EvidenceGroup.StatedBirthDate || FarDates(NewsStatedCheck.StatedBirthDates(news)));
        if (compared.Count == 0 || !compared.All(Far)) return null;
        if (!StatedAges.SearchesEveryName(p.Names) || !news.All(n => n.Stated.ReadsCompletely)) return null;

        if (StatedAgeCheck.HoldsOpen(s, news)) return null;
        return StatedAgeCheck.Concludes(s, p, news) || FarDates(NewsStatedCheck.FullFormBirthDates(news, pair.Real.Kept.AsOf))
            ? ReasonCodes.StatedDobConflict : null;
    }
}
