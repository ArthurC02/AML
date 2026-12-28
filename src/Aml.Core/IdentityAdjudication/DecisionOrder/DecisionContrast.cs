using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal static class DecisionContrast
{
    internal static IReadOnlyList<WouldChangeIf> Of(IdentityResult r, ScreenedPair supplied, IdentityRules rules)
    {
        if (!r.LeavesKeyFieldsOpen()) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.AgreesWithOneOfScatteredDates() == true) return [];

        var decided = new DecidedPair(r, CandidatePair.WithoutTexts(supplied), rules);
        if (BirthDateComparison.AreScattered(decided.Pair.Profile)) return [];
        List<WouldChangeIf?> changes = [decided.UnderAgreeingDocument(), decided.UnderConflictingDocument()];
        if (dob?.Status != ComparisonStatus.Exact)
            changes.AddRange([decided.UnderAgreeingBirth(AssumedBirth(supplied)), BirthApart.Gives(IdentityBasis.ExcludedByGate, BirthApart.Evidence.Detail!)]);
        return [.. changes.OfType<WouldChangeIf>()];
    }

    private static readonly AssumedEvidence DocumentAgrees =
        new(new(EvidenceGroup.Document, Direction.Support, ComparisonStatus.Exact, Strength.Unique), Assumption.Agree, ContrastWords.SameDocumentAgrees);

    private static readonly AssumedEvidence DocumentDiffers =
        new(new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict), Assumption.Conflict, ContrastWords.SameDocumentDiffers);

    private static readonly AssumedEvidence BirthAgrees =
        new(new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High), Assumption.Agree, ContrastWords.FullBirthDateAgrees);

    private static readonly AssumedEvidence BirthApart =
        new(new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.FullDobConflict), Assumption.Conflict,
            ContrastWords.FullBirthDateApart(IdentityParameters.DobToleranceYears));

    private const int AssumedDay = 2;
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, AssumedDay);

    private static ScreenedPair AssumedBirth(ScreenedPair supplied)
    {
        var (s, p) = (supplied.Subject, supplied.Profile);
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return supplied with { Profile = p with { DatesOfBirth = [own] } };
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return supplied with { Subject = s with { DateOfBirth = one } };
        var onRecord = s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null);
        var stand = onRecord is { } partial && partial.IsRealDate() ? new PartialDate(partial.Year, partial.Month ?? 1, AssumedDay) : AnyFullBirthDate;
        return supplied with { Subject = s with { DateOfBirth = stand }, Profile = p with { DatesOfBirth = [stand] } };
    }

    private sealed record AssumedEvidence(Evidence Evidence, Assumption Assumption, string Label)
    {
        public WouldChangeIf Gives(IdentityBasis basis, string code, int? row = null) =>
            new(Evidence.Group, Assumption, row, IdentityBases.Decision(basis, row), code, Describe(basis, code, row));

        public WouldChangeIf Gives(IdentityBasis basis) => Gives(basis, IdentityBases.ConcludingCodes(basis)[0]);

        public WouldChangeIf Says(IdentityDecision decision, string code, string text) => new(Evidence.Group, Assumption, null, decision, code, text);

        private string Describe(IdentityBasis basis, string code, int? row) => basis switch
        {
            IdentityBasis.DirectDocument => ContrastWords.DirectDocument(Label, code),
            IdentityBasis.DirectNameBirth => ContrastWords.DirectNameBirth(Label, code),
            IdentityBasis.DirectDocumentBirth => ContrastWords.DirectDocumentBirth(Label, code),
            IdentityBasis.MatchByWeight => ContrastWords.MatchByWeight(Label, code),
            IdentityBasis.NoMatchByWeight => ContrastWords.NoMatchByWeight(Label, code),
            IdentityBasis.ExcludedByGate => ContrastWords.HardConflict(Label, code),
            _ => row is { } r ? ContrastWords.Stage3Row(Label, r, code) : ContrastWords.StillReview(Label, code),
        };
    }

    private sealed record DecidedPair(IdentityResult Result, CandidatePair Pair, IdentityRules Rules)
    {
        private ScreenedSubject Subject => Pair.Subject;

        private SourceProfile Profile => Pair.Profile;

        private ComparedPair Under(AssumedEvidence a) =>
            new(Pair, ComparedEvidence.Of(Result.Evidence.Values).With(a.Evidence), [.. Result.ReasonCodes.Where(CandidatePair.IsNotesGap)]);

        public WouldChangeIf? UnderAgreeingBirth(ScreenedPair assumed)
        {
            var would = IdentityDecisionPolicy.Decide(assumed, Rules);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : BirthAgrees.Gives(would.Basis(), would.ReasonCodes[0], would.Stage3Row);
        }

        public WouldChangeIf? UnderConflictingDocument()
        {
            if (Pair.Ids.SharesNumber) return null;
            if (!NationalIds.AnotherNumberWouldConflict(Subject, Profile)) return AtStage3(DocumentDiffers);
            return Profile.IsSuspect() || Under(DocumentDiffers).Evidence.HasStrongSupport()
                ? DocumentDiffers.Says(IdentityDecision.Review, ReasonCodes.NationalIdConflict, ContrastWords.NationalIdConflictDowngraded)
                : DocumentDiffers.Says(IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, ContrastWords.NationalIdConflict);
        }

        public WouldChangeIf? UnderAgreeingDocument()
        {
            if (Subject.Identification is { } held && !held.IdentificationType.IsPersonUnique) return null;
            if (Subject.Identification is { } own && NationalIds.Of(Subject, Profile with { Identifications = [.. Profile.Identifications ?? [], own] }).Suspect)
                return DocumentAgrees.Says(IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, ContrastWords.SourceQualityDowngraded);
            var pair = Under(DocumentAgrees);
            if (!Pair.Ids.Suspect && DirectDocumentMatch.Holds(pair)) return DocumentAgrees.Gives(IdentityBasis.DirectDocument);
            return DirectDocumentBirthMatch.Holds(pair) ? DocumentAgrees.Gives(IdentityBasis.DirectDocumentBirth) : AtStage3(DocumentAgrees);
        }

        private WouldChangeIf AtStage3(AssumedEvidence a)
        {
            var pair = Under(a);
            var outcome = Stage3Table.Row(pair);
            var stage3 = a.Gives(IdentityBasis.Stage3, outcome.Code, outcome.Row);
            if (Subject.IsEntity) return stage3;
            var weighed = WeighedPair.Of(pair, Rules);
            if (weighed.MatchHolds() && !DirectNameBirthMatch.RestsOnFirstOfJanuary(pair)) return a.Gives(IdentityBasis.MatchByWeight);
            return weighed.NoMatchHolds() ? a.Gives(IdentityBasis.NoMatchByWeight, ReasonCodes.FsWeightNoMatch, outcome.Row) : stage3;
        }
    }
}
