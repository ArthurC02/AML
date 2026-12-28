using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.Stage3;

internal static class Stage3Table
{
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    internal readonly record struct Outcome(int Row, string Code, bool DeathFirst);

    internal static Outcome Row(ComparedPair pair)
    {
        var e = pair.Evidence;
        var deathFirst = pair.Candidate.Kept.DiedBeforeAccountOpening() && !e.HasStrongSupport();
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        Outcome At(int row) => new(row, Stage3Rows.CodeOf(row)!, deathFirst);
        Outcome Conflicting(Evidence evidence) => new(Stage3Rows.Conflict, evidence.Detail!, deathFirst);
        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);

        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict) return Conflicting(conflict);
        if (supports.Any(v => v.Strength == Strength.Unique)) return At(Stage3Rows.UniqueIdentifier);
        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated) return Conflicting(stated);

        var ruledOut = deathFirst || e.Conflicts(EvidenceGroup.StatedGender) || NativeNames.In(e.Name);
        if (!ruledOut && supports.Any(v => v.Strength == Strength.High) && supports.Length >= IdentityParameters.StrongSupportMinimumCount)
            return At(Stage3Rows.StrongSupport);
        if (!ruledOut && PrerequisitesSettled(e) && e.DateOfBirth?.IsSupport == true) return At(Stage3Rows.ConsistentAtPrecision);

        return At(supports.Length > 0 ? Stage3Rows.PartialSupport : Stage3Rows.NoSupport);
    }

    internal static List<string> Reasons(ComparedPair pair, Outcome outcome)
    {
        var e = pair.Evidence;
        var reasons = new List<string> { outcome.Code };
        if (pair.Candidate.Ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.Conflicts(EvidenceGroup.StatedGender)) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e.Name)) reasons.Add(ReasonCodes.NativeNameConflict);
        if (e.DateOfBirth.IsAYearConversionApart()) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (outcome.DeathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (outcome.Row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Where(e.Conflicts).Select(g => e[g].Detail!));
        return reasons;
    }

    private static bool PrerequisitesSettled(ComparedEvidence e) =>
        new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }.All(e.AgreesExactly)
        && !new[] { EvidenceGroup.Document, EvidenceGroup.Employment }.Any(g => e.GetValueOrDefault(g).IsUnsettled());
}
