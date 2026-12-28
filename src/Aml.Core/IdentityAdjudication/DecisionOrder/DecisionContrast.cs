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
        if (r.Stage3Row is not (Stage3Rows.StrongSupport or Stage3Rows.ConsistentAtPrecision or Stage3Rows.PartialSupport or Stage3Rows.NoSupport)) return [];
        if (r.Evidence.ContainsKey(EvidenceGroup.EntityIdentifier)) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.Detail == Findings.ProfileMultipleDob) return [];

        var real = RealDates.Keep(supplied);
        if (EvidenceBuilder.ProfileDatesScattered(real.Profile)) return [];
        var decided = new DecidedPair(r, supplied, real, NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), rules ?? IdentityRules.Default);
        return [.. Assumptions(dob).Select(decided.WouldChange).OfType<WouldChangeIf>()];
    }

    private sealed record AssumedEvidence(Evidence Evidence, Assumption Assumption, string Label)
    {
        public WouldChangeIf Gives(int? row, IdentityDecision decision, string code) =>
            new(Evidence.Group, Assumption, row, decision, code, Describe(row, decision, code));

        public WouldChangeIf Says(IdentityDecision decision, string code, string text) => new(Evidence.Group, Assumption, null, decision, code, text);

        private string Describe(int? row, IdentityDecision decision, string code) => decision switch
        {
            IdentityDecision.Match => code switch
            {
                DirectDocumentMatch.Reason => ContrastWords.DirectDocument(Label, code),
                DirectNameBirthMatch.Reason => ContrastWords.DirectNameBirth(Label, code),
                DirectDocumentBirthMatch.Reason => ContrastWords.DirectDocumentBirth(Label, code),
                ReasonCodes.FsWeightMatch => ContrastWords.MatchByWeight(Label, code),
                _ => throw new InvalidOperationException($"No MATCH rule is named {code}."),
            },
            IdentityDecision.NoMatch when code == ReasonCodes.FsWeightNoMatch => ContrastWords.NoMatchByWeight(Label, code),
            _ when row is { } r => ContrastWords.Stage3Row(Label, r, code),
            IdentityDecision.NoMatch => ContrastWords.HardConflict(Label, code),
            _ => ContrastWords.StillReview(Label, code),
        };
    }

    private sealed record DecidedPair(IdentityResult Result, ScreenedPair Supplied, RealDates.Pair Real, NationalIds Ids, IdentityRules Rules)
    {
        private ScreenedSubject Subject => Real.Subject;

        private SourceProfile Profile => Real.Profile;

        public WouldChangeIf? WouldChange(AssumedEvidence a) => a.Evidence switch
        {
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Conflict } => a.Gives(null, IdentityDecision.NoMatch, a.Evidence.Detail!),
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
                : a.Gives(would.Stage3Row, would.Decision, would.ReasonCodes[0]);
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
            if (Subject.Document is { } held && !held.DocumentType.IsPersonUnique) return null;
            if (Subject.Document is { } own && NationalIdComparison.CompareNationalIds(Subject, Profile with { Documents = [.. Profile.Documents ?? [], own] }).Suspect)
                return a.Says(IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, ContrastWords.SourceQualityDowngraded(a.Label, ReasonCodes.SourceQualityDowngrade));
            var e = EvidenceUnder(a);
            if (DirectMatchWould(e)) return a.Gives(null, IdentityDecision.Match, DirectDocumentMatch.Reason);
            if (DirectDocumentBirthMatch.Holds(Real, e, CodesWithRecorded())) return a.Gives(null, IdentityDecision.Match, DirectDocumentBirthMatch.Reason);
            return AtStage3(a);
        }

        private WouldChangeIf AtStage3(AssumedEvidence a)
        {
            var e = EvidenceUnder(a);
            var outcome = Stage3Table.Row(e);
            var weighed = Subject.IsEntity ? null : new WeighedPair(FellegiSunter.Weigh(e, Real.Kept, Rules), e, Profile, Ids.Suspect, Rules.MatchWeight);
            var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(Subject, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
            if (weighed is not null && !birthRefused && MatchByWeight.Holds(weighed, CodesWithRecorded()))
                return a.Gives(null, IdentityDecision.Match, ReasonCodes.FsWeightMatch);
            if (weighed is not null && NoMatchByWeight.Holds(weighed) && !NoMatchByWeight.NegativesRestOnOneDocument(weighed))
                return a.Gives(outcome.Row, IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch);
            return a.Gives(outcome.Row, outcome.Decision, outcome.Code);
        }

        private bool DirectMatchWould(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
            !Subject.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(Profile, e, Result.ReasonCodes)
            && DirectDocumentMatch.Against(e, CodesWithRecorded()).Count == 0;

        private IReadOnlyList<string> CodesWithRecorded() =>
            HardConflictGate.DeathBeforeAccountOpening(Subject, Profile) && !Result.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)
                ? [.. Result.ReasonCodes, ReasonCodes.DeathBeforeAccountOpening] : Result.ReasonCodes;
    }

    private const int AssumedDay = 2;
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, AssumedDay);

    private static ScreenedPair AssumedBirth(ScreenedPair supplied)
    {
        var (s, p) = (supplied.Subject, supplied.Profile);
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return supplied with { Profile = p with { DatesOfBirth = [own] } };
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return supplied with { Subject = s with { DateOfBirth = one } };
        var stand = (s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null)) is { } partial && partial.IsRealDate()
            ? new PartialDate(partial.Year, partial.Month ?? 1, AssumedDay) : AnyFullBirthDate;
        return supplied with { Subject = s with { DateOfBirth = stand }, Profile = p with { DatesOfBirth = [stand] } };
    }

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
