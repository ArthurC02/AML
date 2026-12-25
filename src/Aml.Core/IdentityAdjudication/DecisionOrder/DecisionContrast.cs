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

/// <summary>docs/feature/identity-adjudication.md#contrastive-explanation: the decision re-asked under each assumed document or birth date.</summary>
internal static class DecisionContrast
{
    /// <param name="r">What Decide gave this pair with the same arguments: its codes are trusted, not read again.</param>
    internal static IReadOnlyList<WouldChangeIf> Of(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null,
        IdentityRules? rules = null)
    {
        if (r.Stage3Row is not (Stage3Rows.StrongSupport or Stage3Rows.ConsistentAtPrecision or Stage3Rows.PartialSupport or Stage3Rows.NoSupport)) return [];
        if (r.Evidence.ContainsKey(EvidenceGroup.EntityIdentifier)) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.Detail == Findings.ProfileMultipleDob) return [];

        var real = RealDates.Keep(s, p, news, asOf);
        // Scattered DOBs give no contrast also when one fits the calendar pattern (its code then stands for the DOB evidence).
        if (EvidenceBuilder.ProfileDatesScattered(real.Profile)) return [];
        var decided = new DecidedPair(r, s, p, real.Subject, real.Profile, NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), news, asOf, rules ?? IdentityRules.Default);
        return [.. Assumptions(dob).Select(decided.WouldChange).OfType<WouldChangeIf>()];
    }

    private sealed record AssumedEvidence(Evidence Evidence, Assumption Assumption, string Label)
    {
        public WouldChangeIf Gives(int? row, IdentityDecision decision, string code, string? hard = null) => Says(row, decision, code, Describe(Label, decision, row, code, hard));

        public WouldChangeIf Says(int? row, IdentityDecision decision, string code, string text) => new(Evidence.Group, Assumption, row, decision, code, text);
    }

    private sealed record DecidedPair(IdentityResult Result, ScreenedSubject SuppliedSubject, SourceProfile SuppliedProfile, ScreenedSubject Subject, SourceProfile Profile,
        NationalIds Ids, IReadOnlyList<NewsItem> News, DateOnly? AsOf, IdentityRules Rules)
    {
        public WouldChangeIf? WouldChange(AssumedEvidence a) => a.Evidence switch
        {
            // A conflicting full DOB is the validated stage 1 rule, not a stage 3 row.
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Conflict } => a.Gives(null, IdentityDecision.NoMatch, a.Evidence.Detail!, a.Evidence.Detail),
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Support } => UnderAgreeingBirth(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Conflict } => UnderConflictingDocument(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Support } => UnderAgreeingDocument(a),
            _ => AtStage3(a),
        };

        private Dictionary<EvidenceGroup, Evidence> EvidenceUnder(AssumedEvidence a) => new(Result.Evidence) { [a.Evidence.Group] = a.Evidence };

        // The whole decision re-run with the date supplied, so every direct match is asked too.
        private WouldChangeIf? UnderAgreeingBirth(AssumedEvidence a)
        {
            var (customer, profile) = AssumedBirth(SuppliedSubject, SuppliedProfile);
            var would = IdentityDecisionPolicy.Decide(customer, profile, News, AsOf, Rules);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : a.Gives(would.Stage3Row, would.Decision, would.ReasonCodes[0], would.HardConflict);
        }

        private WouldChangeIf? UnderConflictingDocument(AssumedEvidence a)
        {
            if (Ids.SharesNumber) return null;
            if (!NationalIdComparison.NationalIdConflictWouldApply(Subject, Profile)) return AtStage3(a);
            var downgraded = HardConflictGate.SourceQualityConcern(Profile, EvidenceUnder(a), ReasonCodes.NationalIdConflict);
            return a.Says(null, downgraded ? IdentityDecision.Review : IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict,
                downgraded ? ContrastWords.NationalIdConflictDowngraded(ReasonCodes.NationalIdConflict)
                    : ContrastWords.NationalIdConflict(ReasonCodes.NationalIdConflict));
        }

        // The assumed document is the customer's type: UNIQUE support only for a type issued to one natural person.
        private WouldChangeIf? UnderAgreeingDocument(AssumedEvidence a)
        {
            if (Subject.Document is { } held && !held.DocumentType.IsPersonUnique) return null;
            if (Subject.Document is { } own && NationalIdComparison.CompareNationalIds(Subject, Profile with { Documents = [.. Profile.Documents ?? [], own] }).Suspect)
                return a.Says(null, IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, ContrastWords.SourceQualityDowngraded(a.Label, ReasonCodes.SourceQualityDowngrade));
            var e = EvidenceUnder(a);
            if (DirectMatchWould(Result, Subject, Profile, e)) return a.Gives(null, IdentityDecision.Match, DirectDocumentMatch.Reason);
            if (DirectDocumentBirthMatch.Holds(Subject, Profile, e, CodesWithRecorded(Result, Subject, Profile), SuppliedBirth.Of(SuppliedSubject, SuppliedProfile)))
                return a.Gives(null, IdentityDecision.Match, DirectDocumentBirthMatch.Reason);
            return AtStage3(a);
        }

        // Of the direct name and birth match's refusals only the 1 January one can arise here: an agreeing document is already the direct match.
        // The outcome always differs from the result's: the contrast runs on rows 3 to 6, an assumed document makes row 1 or 2.
        private WouldChangeIf AtStage3(AssumedEvidence a)
        {
            var e = EvidenceUnder(a);
            var (row, decision, code) = Stage3Table.Row(e);
            var weights = Rules.MatchWeight;
            var weight = Subject.IsEntity ? null : FellegiSunter.Weigh(e, Subject, Profile, Rules);
            var birthRefused = DirectNameBirthMatch.RestsOnFirstOfJanuary(Subject, e.GetValueOrDefault(EvidenceGroup.DateOfBirth));
            if (weight is not null && !birthRefused && MatchByWeight.Holds(weight, e, Profile, Ids.Suspect, weights, CodesWithRecorded(Result, Subject, Profile)))
                return a.Gives(null, IdentityDecision.Match, ReasonCodes.FsWeightMatch);
            if (weight is not null && NoMatchByWeight.Holds(weight, e, Profile, Ids.Suspect, weights) && !NoMatchByWeight.NegativesRestOnOneDocument(weight, e, weights))
                return a.Gives(row, IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch);
            return a.Gives(row, decision, code);
        }
    }

    // Any real date will do where neither side gives a real one, except a 1 January, on which no birth match concludes.
    private const int AssumedDay = 2;
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, AssumedDay);

    private static (ScreenedSubject Customer, SourceProfile Profile) AssumedBirth(ScreenedSubject s, SourceProfile p)
    {
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return (s, p with { DatesOfBirth = [own] });
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return (s with { DateOfBirth = one }, p);
        var stand = (s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null)) is { } partial && partial.IsRealDate()
            ? new PartialDate(partial.Year, partial.Month ?? 1, AssumedDay) : AnyFullBirthDate;
        return (s with { DateOfBirth = stand }, p with { DatesOfBirth = [stand] });
    }

    private static string Describe(string label, IdentityDecision decision, int? row, string code, string? hard = null) => decision switch
    {
        IdentityDecision.Match => code switch
        {
            DirectDocumentMatch.Reason => ContrastWords.DirectDocument(label, code),
            DirectNameBirthMatch.Reason => ContrastWords.DirectNameBirth(label, code),
            DirectDocumentBirthMatch.Reason => ContrastWords.DirectDocumentBirth(label, code),
            ReasonCodes.FsWeightMatch => ContrastWords.MatchByWeight(label, code),
            _ => throw new InvalidOperationException($"No MATCH rule is named {code}."),
        },
        IdentityDecision.NoMatch when code == ReasonCodes.FsWeightNoMatch => ContrastWords.NoMatchByWeight(label, code),
        _ when row is { } r => ContrastWords.Stage3Row(label, r, code),
        IdentityDecision.NoMatch when hard is not null => ContrastWords.HardConflict(label, hard),
        _ => ContrastWords.StillReview(label, code),
    };

    private static bool DirectMatchWould(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        !s.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(p, e, r.HardConflict, r.ReasonCodes)
        && DirectDocumentMatch.Against(e, CodesWithRecorded(r, s, p)).Count == 0;

    // What IdentityDecisionPolicy.Decide hands the MATCH paths: r may lack DEATH_BEFORE_ACCOUNT_OPENING beside HIGH or UNIQUE support, so add it once.
    private static IReadOnlyList<string> CodesWithRecorded(IdentityResult r, ScreenedSubject s, SourceProfile p) =>
        HardConflictGate.DeathBeforeAccountOpening(s, p) && !r.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening)
            ? [.. r.ReasonCodes, ReasonCodes.DeathBeforeAccountOpening] : r.ReasonCodes;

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
