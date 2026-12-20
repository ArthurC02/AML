using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.Stage3;

/// <summary>docs/domain/identity-rules.md#stage-3-table: the row, and the codes recorded beside it.</summary>
internal static class Stage3Table
{
    // A DOB or Profile gender conflict never reaches stage 3: the gate closes it (HardConflictGate.Check).
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    // A TEMPORAL_ROLE conflict reaching stage 3 is only the advisory age hint: a role-table one stops at the gate.
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    /// <param name="deathFirst">The contrast leaves it false: each of its assumptions is HIGH or UNIQUE support or a conflict, under which it never holds.</param>
    internal static (int, IdentityDecision, string) Row(IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool deathFirst = false)
    {
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);
        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict)
            return (Stage3Rows.Conflict, IdentityDecision.Review, conflict.Detail!);

        // An agreeing document outranks what news states next to a name: that conflict is recorded beside row 2.
        if (supports.Any(v => v.Strength == Strength.Unique))
            return (Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement);

        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated)
            return (Stage3Rows.Conflict, IdentityDecision.Review, stated.Detail!);

        // These rule out rows 3 and 4 without concluding; the notes' far birth date blocks only the automatic MATCH.
        var oppositeGenders = e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict;
        var recordedConflict = NativeNames.In(e.GetValueOrDefault(EvidenceGroup.Name)) || deathFirst;
        if (!oppositeGenders && !recordedConflict && supports.Any(v => v.Strength == Strength.High) && supports.Length >= IdentityParameters.StrongSupportMinimumCount)
            return (Stage3Rows.StrongSupport, IdentityDecision.ProbableMatch, ReasonCodes.StrongSupportCombination);

        var dobAgrees = e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.IsSupport == true;
        if (PrerequisitesSettled(e) && !oppositeGenders && !recordedConflict && dobAgrees)
            return (Stage3Rows.ConsistentAtPrecision, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision);

        return supports.Length > 0
            ? (Stage3Rows.PartialSupport, IdentityDecision.Review, ReasonCodes.PartialSupportOnly)
            : (Stage3Rows.NoSupport, IdentityDecision.Review, ReasonCodes.NoNonPrerequisiteSupport);
    }

    internal static List<string> Reasons(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, int row, string code, bool deathFirst,
        IReadOnlyList<string> held, DirectNameBirthMatch.Outcome? nameBirth)
    {
        var reasons = new List<string> { code };
        if (pair.Ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e[EvidenceGroup.Name])) reasons.Add(ReasonCodes.NativeNameConflict);
        if (EvidenceBuilder.CalendarYearPattern(e)) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (deathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Select(g => e.GetValueOrDefault(g)).Where(v => v?.Status == ComparisonStatus.Conflict).Select(v => v!.Detail!));
        reasons.AddRange(held.Distinct().Where(c => !reasons.Contains(c)));
        if (NoBilateralDirectIdentifier(pair)) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Common }) reasons.Add(DirectNameBirthMatch.CommonName);
        return reasons;
    }

    internal static bool PrerequisitesSettled(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }.All(g => e.GetValueOrDefault(g)?.Status == ComparisonStatus.Exact)
        && !new[] { EvidenceGroup.Document, EvidenceGroup.Employment }.Any(g => EvidenceBuilder.IsUnsettled(e.GetValueOrDefault(g)));

    /// <summary>docs/domain/identity-rules.md#hit-prerequisites-and-direct-identifiers.</summary>
    private static bool NoBilateralDirectIdentifier(CandidatePair pair) =>
        !BothHaveFullDob(pair.Subject, pair.Profile) && !BothHaveComparableDocument(pair.Subject, pair.Profile);

    private static bool BothHaveFullDob(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth?.Precision == DatePrecision.Day && p.DatesOfBirth.Any(d => d.Precision == DatePrecision.Day);

    private static bool BothHaveComparableDocument(ScreenedSubject s, SourceProfile p) =>
        s.Document is { } d && (p.Documents ?? []).Any(x => x.IsComparableWith(d, person: true));
}
