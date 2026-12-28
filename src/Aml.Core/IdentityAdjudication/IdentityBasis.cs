namespace Aml.Core.IdentityAdjudication;

public enum IdentityBasis
{
    ExcludedByGate,
    HeldByPendingRule,
    HeldForSourceQuality,
    DirectDocument,
    DirectNameBirth,
    DirectDocumentBirth,
    DirectEntityIdentifier,
    MatchByWeight,
    NoMatchByWeight,
    Stage3,
    NonPersonRecord,
}

internal static class IdentityBases
{
    internal const string Downgrade = ReasonCodes.SourceQualityDowngrade;

    internal static readonly IReadOnlySet<string> ValidatedGateRules = new HashSet<string>
        { ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.FullDobConflict, ReasonCodes.DobConflict, ReasonCodes.StatedDobConflict, ReasonCodes.GenderConflict,
          ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.NationalIdConflict };

    internal static readonly IReadOnlySet<string> PendingGateRules = new HashSet<string> { ReasonCodes.ImpossibleRoleAtReportedEvent };

    internal static IReadOnlyList<string> ConcludingCodes(IdentityBasis rule) => rule switch
    {
        IdentityBasis.DirectDocument => [ReasonCodes.DirectMatchOnDocument, ReasonCodes.UniqueIdentifierAgreement],
        IdentityBasis.DirectNameBirth => [ReasonCodes.DirectMatchOnNameAndBirth],
        IdentityBasis.DirectDocumentBirth => [ReasonCodes.DirectMatchOnDocumentAndBirth, ReasonCodes.UniqueIdentifierAgreement],
        IdentityBasis.DirectEntityIdentifier => [ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement],
        IdentityBasis.MatchByWeight => [ReasonCodes.FsWeightMatch],
        IdentityBasis.NoMatchByWeight => [ReasonCodes.FsWeightNoMatch],
        _ => [],
    };

    internal static IdentityDecision Decision(IdentityBasis basis, int? row) =>
        Conclusion(basis) ?? (Stage3Rows.IsProbableMatch(row) ? IdentityDecision.ProbableMatch : IdentityDecision.Review);

    private static IdentityDecision? Conclusion(IdentityBasis basis) => basis switch
    {
        IdentityBasis.ExcludedByGate or IdentityBasis.NoMatchByWeight => IdentityDecision.NoMatch,
        IdentityBasis.DirectDocument or IdentityBasis.DirectNameBirth or IdentityBasis.DirectDocumentBirth
            or IdentityBasis.DirectEntityIdentifier or IdentityBasis.MatchByWeight => IdentityDecision.Match,
        _ => null,
    };

    internal static IdentityBasis? Of(IdentityDecision decision, string? hardConflict, IReadOnlyList<string> codes)
    {
        if (codes is not [var first, ..]) return null;
        if (hardConflict is not null) return first == hardConflict ? OfGate(decision, codes.Contains(Downgrade)) : null;
        var basis = OfDecidingCode(first);
        return decision == Conclusion(basis) || Conclusion(basis) is null && decision is IdentityDecision.Review or IdentityDecision.ProbableMatch ? basis : null;
    }

    internal static bool GateFits(IdentityBasis basis, string rule) => (basis == IdentityBasis.HeldByPendingRule ? PendingGateRules : ValidatedGateRules).Contains(rule);

    internal static bool Decides(string code) => Conclusion(OfDecidingCode(code)) is not null || ValidatedGateRules.Contains(code) || PendingGateRules.Contains(code);

    internal static bool RowFits(IdentityBasis basis, int? row, string decidingCode) => basis switch
    {
        IdentityBasis.Stage3 => Stage3Rows.IsDecidedBy(row, decidingCode),
        IdentityBasis.NoMatchByWeight => Stage3Rows.Exists(row),
        IdentityBasis.NonPersonRecord => RowFitsNonPersonRecord(row, decidingCode),
        _ => row is null,
    };

    private static IdentityBasis OfDecidingCode(string code) => code switch
    {
        ReasonCodes.SourceQualityDowngrade => IdentityBasis.HeldForSourceQuality,
        ReasonCodes.DirectMatchOnDocument => IdentityBasis.DirectDocument,
        ReasonCodes.DirectMatchOnNameAndBirth => IdentityBasis.DirectNameBirth,
        ReasonCodes.DirectMatchOnDocumentAndBirth => IdentityBasis.DirectDocumentBirth,
        ReasonCodes.DirectEntityIdentifierMatch => IdentityBasis.DirectEntityIdentifier,
        ReasonCodes.FsWeightMatch => IdentityBasis.MatchByWeight,
        ReasonCodes.FsWeightNoMatch => IdentityBasis.NoMatchByWeight,
        ReasonCodes.NonPersonSubjectReview or ReasonCodes.EntityIdentifierConflict or ReasonCodes.EntityIdentifierAgreement
            or ReasonCodes.EntitySeniorManagerAgreement or ReasonCodes.EntityNameAgreement => IdentityBasis.NonPersonRecord,
        _ => IdentityBasis.Stage3,
    };

    private static IdentityBasis? OfGate(IdentityDecision decision, bool downgraded) => (decision, downgraded) switch
    {
        (IdentityDecision.NoMatch, false) => IdentityBasis.ExcludedByGate,
        (IdentityDecision.Review, true) => IdentityBasis.HeldForSourceQuality,
        (IdentityDecision.Review, false) => IdentityBasis.HeldByPendingRule,
        _ => null,
    };

    private static bool RowFitsNonPersonRecord(int? row, string decidingCode) => decidingCode switch
    {
        ReasonCodes.EntityIdentifierConflict => row == Stage3Rows.Conflict,
        ReasonCodes.EntityIdentifierAgreement => row == Stage3Rows.UniqueIdentifier,
        ReasonCodes.EntitySeniorManagerAgreement => row == Stage3Rows.PartialSupport,
        ReasonCodes.EntityNameAgreement => row is null or Stage3Rows.PartialSupport,
        _ => row is null,
    };
}
