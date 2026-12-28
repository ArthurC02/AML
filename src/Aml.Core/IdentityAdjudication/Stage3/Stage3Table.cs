using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.Stage3;

internal static class Stage3Table
{
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    internal readonly record struct Outcome(int Row, string Code, bool DeathFirst);

    internal static Outcome Row(IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool deathFirst = false)
    {
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        Outcome At(int row) => new(row, Stage3Rows.CodeOf(row)!, deathFirst);
        Outcome Conflicting(Evidence evidence) => new(Stage3Rows.Conflict, evidence.Detail!, deathFirst);
        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);

        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict) return Conflicting(conflict);
        if (supports.Any(v => v.Strength == Strength.Unique)) return At(Stage3Rows.UniqueIdentifier);
        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated) return Conflicting(stated);

        var oppositeGenders = e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict;
        var recordedConflict = NativeNames.In(e.GetValueOrDefault(EvidenceGroup.Name)) || deathFirst;
        if (!oppositeGenders && !recordedConflict && supports.Any(v => v.Strength == Strength.High) && supports.Length >= IdentityParameters.StrongSupportMinimumCount)
            return At(Stage3Rows.StrongSupport);

        var dobAgrees = e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.IsSupport == true;
        if (PrerequisitesSettled(e) && !oppositeGenders && !recordedConflict && dobAgrees) return At(Stage3Rows.ConsistentAtPrecision);

        return At(supports.Length > 0 ? Stage3Rows.PartialSupport : Stage3Rows.NoSupport);
    }

    internal static List<string> Reasons(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, Outcome outcome)
    {
        var reasons = new List<string> { outcome.Code };
        if (pair.Ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e[EvidenceGroup.Name])) reasons.Add(ReasonCodes.NativeNameConflict);
        if (e.GetValueOrDefault(EvidenceGroup.DateOfBirth).IsAYearConversionApart()) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (outcome.DeathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (outcome.Row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Select(g => e.GetValueOrDefault(g)).Where(v => v?.Status == ComparisonStatus.Conflict).Select(v => v!.Detail!));
        return reasons;
    }

    internal static bool PrerequisitesSettled(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }.All(g => e.GetValueOrDefault(g)?.Status == ComparisonStatus.Exact)
        && !new[] { EvidenceGroup.Document, EvidenceGroup.Employment }.Any(g => e.GetValueOrDefault(g).IsUnsettled());

    internal static bool NoBilateralDirectIdentifier(CandidatePair pair) =>
        !BothHaveFullDob(pair.Subject, pair.Profile) && !BothHaveComparableIdentification(pair.Subject, pair.Profile);

    private static bool BothHaveFullDob(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth?.Precision == DatePrecision.Day && p.DatesOfBirth.Any(d => d.Precision == DatePrecision.Day);

    private static bool BothHaveComparableIdentification(ScreenedSubject s, SourceProfile p) =>
        s.Identification is { } d && (p.Identifications ?? []).Any(x => x.IsComparableWith(d, person: true));
}
