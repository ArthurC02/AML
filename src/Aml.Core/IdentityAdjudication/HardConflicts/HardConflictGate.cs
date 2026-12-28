using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.HardConflicts;

internal sealed class HardConflictGate(ComparedPair pair)
{
    private readonly ScreenedSubject s = pair.Subject;
    private readonly SourceProfile p = pair.Profile;
    private readonly ComparedEvidence evidence = pair.Evidence;

    internal static IReadOnlySet<string> ValidatedReasonCodes => IdentityBases.ValidatedGateRules;

    internal IdentityResult? Decide() => Check() is { } rule ? Decision(rule) : null;

    internal string? Check() =>
        DeathBeforeCustomerBirth()
        ?? Conflict(EvidenceGroup.TemporalRole, ReasonCodes.ImpossibleAgeAtReportedEvent)
        ?? Conflict(EvidenceGroup.DateOfBirth, ReasonCodes.FullDobConflict)
        ?? Conflict(EvidenceGroup.DateOfBirth, ReasonCodes.DobConflict)
        ?? StatedConflict()
        ?? Conflict(EvidenceGroup.Gender, ReasonCodes.GenderConflict)
        ?? (pair.Candidate.Ids.Conflict ? ReasonCodes.NationalIdConflict : null)
        ?? Conflict(EvidenceGroup.TemporalRole, ReasonCodes.ImpossibleRoleAtReportedEvent);

    private IdentityResult Decision(string rule)
    {
        var shown = TemporalConsistency.WithoutAgeHint(pair);
        if (!ValidatedReasonCodes.Contains(rule)) return IdentityResult.HeldByPendingRule(shown, rule);
        return SourceQualityConcern(rule) ? IdentityResult.HeldForSourceQuality(shown, rule) : IdentityResult.ExcludedByGate(shown, rule);
    }

    internal bool SourceQualityConcern(string rule) =>
        p.IsSuspect() || evidence.HasStrongSupport() || rule switch
        {
            ReasonCodes.FullDobConflict or ReasonCodes.DobConflict => BirthDateComparison.AreScattered(p),
            ReasonCodes.DeathBeforeCustomerBirth => p.DeceasedFlagContradictsDate() || BirthDateComparison.AreScattered(p),
            ReasonCodes.GenderConflict => false,
            ReasonCodes.NationalIdConflict => pair.Candidate.Ids.Suspect,
            _ => p.Roles.Any(HasSuspectDate),
        };

    private bool HasSuspectDate(ProfileRole role) =>
        role.From is { } from
        && (!SourceValues.HasValue(role.Organization)
            || from.Precision == DatePrecision.Year
            || p.DatesOfBirth.Any(d => d.MaxAgeAt(from) < IdentityParameters.MinimumRoleAge));

    private string? Conflict(EvidenceGroup group, string rule) =>
        evidence.GetValueOrDefault(group) is { Status: ComparisonStatus.Conflict } compared && compared.Detail == rule ? rule : null;

    private string? DeathBeforeCustomerBirth() =>
        !s.IsEntity && s.DateOfBirth is { } born && p.DateOfDeath is { } death
        && death.IsBefore(born) && death.IsMoreThanYearsApart(born, IdentityParameters.DobToleranceYears)
            ? ReasonCodes.DeathBeforeCustomerBirth : null;

    private string? StatedConflict()
    {
        var news = pair.Candidate.Texts.News;
        if (s.DateOfBirth is not { } born || p.DatesOfBirth.Count > 0 || evidence.HasStrongSupport()) return null;
        var compared = new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(evidence.GetValueOrDefault)
            .OfType<Evidence>().Where(v => v.Status is not (ComparisonStatus.Uncertain or ComparisonStatus.SubjectMissing)).ToList();
        bool FarDates(List<PartialDate> dates) => dates.Count > 0 && dates.TrueForAll(d => born.IsMoreThanYearsApart(d, IdentityParameters.DobToleranceYears));
        bool Far(Evidence v) => v.Status == ComparisonStatus.Conflict && (v.Group != EvidenceGroup.StatedBirthDate || FarDates(NewsStatedCheck.StatedBirthDates(news)));
        if (compared.Count == 0 || !compared.All(Far)) return null;
        if (!StatedAges.SearchesEveryName(p.Names) || !news.All(n => n.Stated.ReadsCompletely)) return null;

        if (StatedAgeCheck.HoldsOpen(s, news)) return null;
        return StatedAgeCheck.Concludes(s, p, news) || FarDates(NewsStatedCheck.FullFormBirthDates(news, pair.Candidate.Kept.AsOf))
            ? ReasonCodes.StatedDobConflict : null;
    }
}
