using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.DecisionOrder;

internal static class DecisionContrast
{
    internal static IReadOnlyList<WouldChangeIf> Of(IdentityResult r, ScreenedPair supplied, IdentityRules? rules = null)
    {
        if (!r.LeavesKeyFieldsOpen()) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.AgreesWithOneOfScatteredDates() == true) return [];

        var real = RealDates.Keep(supplied);
        if (EvidenceBuilder.ProfileDatesScattered(real.Profile)) return [];
        var decided = new DecidedPair(r, supplied, real, NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), rules ?? IdentityRules.Default);
        return [.. Assumptions(dob).Select(decided.WouldChange).OfType<WouldChangeIf>()];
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

    private sealed record DecidedPair(IdentityResult Result, ScreenedPair Supplied, RealDates.Pair Real, NationalIds Ids, IdentityRules Rules)
    {
        private ScreenedSubject Subject => Real.Subject;

        private SourceProfile Profile => Real.Profile;

        public WouldChangeIf? WouldChange(AssumedEvidence a) => a.Evidence switch
        {
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Conflict } => a.Gives(IdentityBasis.ExcludedByGate, a.Evidence.Detail!),
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Support } => UnderAgreeingBirth(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Conflict } => UnderConflictingDocument(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Support } => UnderAgreeingDocument(a),
            _ => AtStage3(a),
        };

        private Dictionary<EvidenceGroup, Evidence> EvidenceUnder(AssumedEvidence a) => new(Result.Evidence) { [a.Evidence.Group] = a.Evidence };

        private WouldChangeIf? UnderAgreeingBirth(AssumedEvidence a)
        {
            var would = IdentityDecisionPolicy.Decide(AssumedBirth(Supplied), Rules);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : a.Gives(would.Basis(), would.ReasonCodes[0], would.Stage3Row);
        }

        private static ScreenedPair AssumedBirth(ScreenedPair supplied)
        {
            var (s, p) = (supplied.Subject, supplied.Profile);
            if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return supplied with { Profile = p with { DatesOfBirth = [own] } };
            if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return supplied with { Subject = s with { DateOfBirth = one } };
            var onRecord = s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null);
            var stand = onRecord is { } partial && partial.IsRealDate() ? new PartialDate(partial.Year, partial.Month ?? 1, AssumedDay) : AnyFullBirthDate;
            return supplied with { Subject = s with { DateOfBirth = stand }, Profile = p with { DatesOfBirth = [stand] } };
        }

        private WouldChangeIf? UnderConflictingDocument(AssumedEvidence a)
        {
            if (Ids.SharesNumber) return null;
            if (!NationalIdComparison.NationalIdConflictWouldApply(Subject, Profile)) return AtStage3(a);
            var downgraded = HardConflictGate.SourceQualityConcern(Profile, EvidenceUnder(a), ReasonCodes.NationalIdConflict);
            return a.Says(downgraded ? IdentityDecision.Review : IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict,
                downgraded ? ContrastWords.NationalIdConflictDowngraded(ReasonCodes.NationalIdConflict)
                    : ContrastWords.NationalIdConflict(ReasonCodes.NationalIdConflict));
        }

        private WouldChangeIf? UnderAgreeingDocument(AssumedEvidence a)
        {
            if (Subject.Identification is { } held && !held.IdentificationType.IsPersonUnique) return null;
            if (Subject.Identification is { } own && NationalIdComparison.CompareNationalIds(Subject, Profile with { Identifications = [.. Profile.Identifications ?? [], own] }).Suspect)
                return a.Says(IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, ContrastWords.SourceQualityDowngraded(a.Label, ReasonCodes.SourceQualityDowngrade));
            var e = EvidenceUnder(a);
            if (DirectMatchWould(e)) return a.Gives(IdentityBasis.DirectDocument);
            if (DirectDocumentBirthMatch.Holds(Real, e, CodesWithRecorded())) return a.Gives(IdentityBasis.DirectDocumentBirth);
            return AtStage3(a);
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

        private bool DirectMatchWould(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
            !Subject.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(Profile, e, Result.ReasonCodes)
            && DirectDocumentMatch.Against(e, CodesWithRecorded()).Count == 0;

        private IReadOnlyList<string> CodesWithRecorded() =>
            HardConflictGate.DeathBeforeAccountOpening(Subject, Profile) && !Result.RecordsDeathBeforeAccountOpening()
                ? [.. Result.ReasonCodes, ReasonCodes.DeathBeforeAccountOpening] : Result.ReasonCodes;
    }

    private const int AssumedDay = 2;
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, AssumedDay);

    private static List<AssumedEvidence> Assumptions(Evidence? dob)
    {
        var assumptions = new List<AssumedEvidence>
        {
            new(new(EvidenceGroup.Document, Direction.Support, ComparisonStatus.Exact, Strength.Unique), Assumption.Agree, ContrastWords.SameDocumentAgrees),
            new(new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict), Assumption.Conflict, ContrastWords.SameDocumentDiffers),
        };
        if (dob?.Status != ComparisonStatus.Exact)
        {
            assumptions.Add(new(new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High), Assumption.Agree, ContrastWords.FullBirthDateAgrees));
            assumptions.Add(new(new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.FullDobConflict), Assumption.Conflict,
                ContrastWords.FullBirthDateApart(EvidenceBuilder.DobToleranceYears)));
        }
        return assumptions;
    }
}
