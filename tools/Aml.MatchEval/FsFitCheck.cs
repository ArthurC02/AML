using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal sealed partial class FsFit
{
    internal static void SelfCheck()
    {
        var fit = new FsFit();
        ObserveFixture(fit);
        CheckSignExclusion(fit);
        CheckEffectiveDates();
    }

    private static void AddPair(FsFit fit, int truth, bool different, bool birthConflict)
    {
        var status = different ? ComparisonStatus.Conflict : ComparisonStatus.Exact;
        var gender = new Evidence(EvidenceGroup.Gender, Direction.Prerequisite, status);
        var birth = new Evidence(EvidenceGroup.DateOfBirth, Direction.Conflict, birthConflict ? ComparisonStatus.Conflict : ComparisonStatus.ProfileMissing);
        var stated = new Evidence(EvidenceGroup.StatedGender, Direction.Neutral, ComparisonStatus.Exact);
        var evidence = new[] { gender, birth, stated }.ToDictionary(e => e.Group);
        var term = new MatchWeightTerm(different ? "GENDER:DIFFERENT" : "GENDER:EXACT", null, null, 0);
        fit.Observe(truth, IdentityResult.AtStage3(evidence, Stage3Rows.NoSupport, [ReasonCodes.NoNonPrerequisiteSupport])
            .Weighed(new("fixture", 0, [term, new("STATED_GENDER:AGREES", null, null, 0, Restates: "GENDER")])));
    }

    private static void ObserveFixture(FsFit fit)
    {
        AddPair(fit, 0, true, true);
        AddPair(fit, 0, true, false);
        AddPair(fit, 0, false, false);
        AddPair(fit, 1, true, false);
        AddPair(fit, 1, false, false);
        AddPair(fit, 1, false, false);
        AddPair(fit, 2, false, true);
        var result = fit.Finish(1);
        var exact = result.Levels.Single(r => r.Level == "GENDER:EXACT");
        var birth = result.Levels.Single(r => r.Level == "DATE_OF_BIRTH:DAY");
        var stated = result.Levels.Single(r => r.Level == "STATED_GENDER:AGREES");
        if (exact.Same != 1 || exact.Different != 2 || exact.SameCompared != 3 || exact.DifferentCompared != 3 ||
            exact.M != 1.5 / 4.5 || exact.U != 2.5 / 4.5 || exact.Reason != "opposite sign" ||
            birth.SameCompared != 1 || birth.DifferentCompared != 0 || stated.SameCompared != 0 ||
            result.Parameters.Levels.Count != 0 || result.Levels.Count != FellegiSunter.AllLevels.Count)
            throw new InvalidDataException("FS supervised counts, denominators or sign exclusion differ.");
    }

    private static void CheckSignExclusion(FsFit fit)
    {
        for (var i = 0; i < 3; i++)
        {
            AddPair(fit, 0, false, false);
            AddPair(fit, 1, true, false);
        }
        var supported = fit.Finish(2).Parameters;
        if (supported.Levels.Count != 2 || supported.Levels["GENDER:EXACT"] != new FellegiSunterLevel(4.5 / 7.5, 2.5 / 7.5) ||
            supported.Levels["GENDER:DIFFERENT"] != new FellegiSunterLevel(2.5 / 7.5, 4.5 / 7.5) ||
            fit.Finish(3).Parameters.Levels.Count != 0)
            throw new InvalidDataException("FS supervision must require the minimum on both sides and preserve supported ratios.");
    }

    private static FsCase TwoBirthDates()
    {
        var dob = new PartialDate(1980, 5, 20);
        ScreenedSubject customer = new(SubjectRole.Customer, null, ["Fixture"], null, dob, [], null, null, null, null, [], []);
        SourceProfile profile = new(ProfileKey.Of("1"), null, ["Fixture"], [dob, new(1980, 6, 20)], [], [], [], [], [], [], null, [], []);
        var date = new DateOnly(2026, 11, 26);
        var identity = IdentityDecisionPolicy.Decide(new(customer, profile, [], date), IdentityRules.Default);
        var pair = new FsPair(profile, [], identity, 0, "PEP", ConditionStatus.Hit, ConditionStatus.Hit, default);
        return new(customer, date, [pair]);
    }

    private static void CheckEffectiveDates()
    {
        const string level = "DATE_OF_BIRTH:DAY";
        var probabilities = new FellegiSunterLevel(0.6, 0.4);
        var set = new FellegiSunterParameters
        {
            Version = Version,
            Levels = new Dictionary<string, FellegiSunterLevel> { [level] = probabilities },
            NoMatchAtOrBelow = null,
            MatchAtOrAbove = null
        };
        var estimate = new LevelEstimate(level, 1, 0, 1, 0, 0.6, 0.4, Math.Log2(1.5), "weighted");
        var result = FilterWeights(new(set, [estimate]), [TwoBirthDates()], CancellationToken.None);
        var range = result.Levels.Single().Effective;
        if (result.Parameters.Levels.GetValueOrDefault(level) != probabilities ||
            range is not { Count: 1, Opposite: 0, Minimum: 0, Maximum: 0 })
            throw new InvalidDataException("Two Profile birth dates must floor this agreement at zero and keep the fitted level.");
    }
}
