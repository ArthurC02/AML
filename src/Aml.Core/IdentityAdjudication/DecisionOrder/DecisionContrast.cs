using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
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

        var real = RealDates.Keep(supplied);
        if (BirthDateComparison.AreScattered(real.Profile)) return [];
        var decided = new DecidedPair(r, real, NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), rules);
        List<WouldChangeIf?> changes =
            [decided.UnderAgreeingDocument(), decided.UnderConflictingDocument(NationalIdComparison.NationalIdConflictWouldApply(real.Subject, real.Profile))];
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

    private sealed record DecidedPair(IdentityResult Result, RealDates.Pair Real, NationalIds Ids, IdentityRules Rules)
    {
        private ScreenedSubject Subject => Real.Subject;

        private SourceProfile Profile => Real.Profile;

        private Dictionary<EvidenceGroup, Evidence> EvidenceUnder(AssumedEvidence a) => new(Result.Evidence) { [a.Evidence.Group] = a.Evidence };

        public WouldChangeIf? UnderAgreeingBirth(ScreenedPair assumed)
        {
            var would = IdentityDecisionPolicy.Decide(assumed, Rules);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : BirthAgrees.Gives(would.Basis(), would.ReasonCodes[0], would.Stage3Row);
        }

        public WouldChangeIf? UnderConflictingDocument(bool nationalIdsConflict)
        {
            if (Ids.SharesNumber) return null;
            if (!nationalIdsConflict) return AtStage3(DocumentDiffers);
            return HardConflictGate.SourceQualityConcern(Profile, EvidenceUnder(DocumentDiffers), ReasonCodes.NationalIdConflict)
                ? DocumentDiffers.Says(IdentityDecision.Review, ReasonCodes.NationalIdConflict, ContrastWords.NationalIdConflictDowngraded)
                : DocumentDiffers.Says(IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, ContrastWords.NationalIdConflict);
        }

        public WouldChangeIf? UnderAgreeingDocument()
        {
            if (Subject.Identification is { } held && !held.IdentificationType.IsPersonUnique) return null;
            if (Subject.Identification is { } own && NationalIdComparison.CompareNationalIds(Subject, Profile with { Identifications = [.. Profile.Identifications ?? [], own] }).Suspect)
                return DocumentAgrees.Says(IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, ContrastWords.SourceQualityDowngraded);
            var e = EvidenceUnder(DocumentAgrees);
            if (!Subject.IsEntity && DirectDocumentMatch.Holds(Profile, e) && !Result.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade)
                && DirectDocumentMatch.Against(e, CodesWithRecorded()).Count == 0) return DocumentAgrees.Gives(IdentityBasis.DirectDocument);
            return DirectDocumentBirthMatch.Holds(Real, e, CodesWithRecorded()) ? DocumentAgrees.Gives(IdentityBasis.DirectDocumentBirth) : AtStage3(DocumentAgrees);
        }

        private WouldChangeIf AtStage3(AssumedEvidence a)
        {
            var e = EvidenceUnder(a);
            var outcome = Stage3Table.Row(e);
            var weighed = Subject.IsEntity ? null : new WeighedPair(FellegiSunter.Weigh(e, Real.Kept, Rules), e, Profile, Ids.Suspect, Rules.MatchWeight);
            var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(Subject, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
            if (weighed is not null && !birthRefused && MatchByWeight.Holds(weighed, CodesWithRecorded()))
                return a.Gives(IdentityBasis.MatchByWeight);
            if (weighed is not null && NoMatchByWeight.Holds(weighed) && !NoMatchByWeight.NegativesRestOnOneDocument(weighed))
                return a.Gives(IdentityBasis.NoMatchByWeight, ReasonCodes.FsWeightNoMatch, outcome.Row);
            return a.Gives(IdentityBasis.Stage3, outcome.Code, outcome.Row);
        }

        private IReadOnlyList<string> CodesWithRecorded() =>
            HardConflictGate.DeathBeforeAccountOpening(Subject, Profile) && !Result.RecordsDeathBeforeAccountOpening()
                ? [.. Result.ReasonCodes, ReasonCodes.DeathBeforeAccountOpening] : Result.ReasonCodes;
    }
}
