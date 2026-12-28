using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal static partial class FsThresholds
{
    internal static void SelfCheck()
    {
        CheckWrongCaseVeto();
        if (Metrics.ErrorUpper95(0, 298) <= .01 || Metrics.ErrorUpper95(0, 299) > .01 ||
            Metrics.ErrorUpper95(0, 597) <= .005 || Metrics.ErrorUpper95(0, 598) > .005)
            throw new InvalidDataException("The exact one-sided bound must reject insufficient exposure.");
        var different = new Pair(1, false, ConditionStatus.Hit, IdentityDecision.Review, ScreeningAssessment.NoHit, -4, true, false, true, false);
        var same = different with { IdentityTruth = 0, Truth = ScreeningAssessment.Hit, Weight = -2 };
        CheckCuts(different, same);
        CheckCaseBound(same);
    }

    private static Trial One(Pair p) => new([p], Answer(p.SourceRead, p.Baseline), p.Truth, p.Sanction);

    private static void CheckCuts(Pair different, Pair same)
    {
        if (FindCut([One(different), One(same)], [different, same], true) != -3 ||
            ConcludesCorrectCases([new([different, same], ScreeningAssessment.Review, ScreeningAssessment.Hit, false)], -4, true))
            throw new InvalidDataException("The lower cut must protect exposed same persons and leave a partly open Case in review.");
        var positive = same with { CanMatch = true, CanReject = false, Weight = 4 };
        var stranger = positive with { IdentityTruth = 1, Truth = ScreeningAssessment.NoHit, Weight = 2 };
        if (FindCut([One(positive), One(stranger)], [positive, stranger], false) != 3 ||
            ConcludesCorrectCases([One(positive)], 5, false))
            throw new InvalidDataException("The upper cut must protect exposed strangers and retain support after its margin.");
        var lowCandidates = new[] { different with { Weight = 2 }, same with { Weight = 4 } };
        var highCandidates = new[] { positive with { Weight = -2 }, stranger with { Weight = -4 } };
        if (FindCut(lowCandidates.Select(One).ToList(), lowCandidates, true) != 3 ||
            FindCut(highCandidates.Select(One).ToList(), highCandidates, false) != -3)
            throw new InvalidDataException("Threshold search must cover observed scores on both sides of zero.");
        CheckOverlap(lowCandidates, highCandidates);
    }

    private static void CheckCaseBound(Pair same)
    {
        var clustered = Exposure([new([same, same], Answer(same.SourceRead, same.Baseline), same.Truth, false), One(same with { Weight = -5 })],
            true, false, p => p.Weight == -5);
        if (clustered.GuardExposed != 3 || clustered.GuardExposedCases != 2 || clustered.Wrong != 1 || clustered.WrongCases != 1 ||
            Math.Abs(clustered.CaseUpper95!.Value - Math.Sqrt(.95)) > 1e-10)
            throw new InvalidDataException("The error bound for one adverse Case out of two must use unique Cases.");
    }

    private static void CheckOverlap(Pair[] lowCandidates, Pair[] highCandidates)
    {
        List<Trial> crossed = [One(lowCandidates[0]), One(highCandidates[0])];
        crossed.AddRange(Enumerable.Repeat(One(lowCandidates[1] with { Sanction = true }), 598));
        crossed.AddRange(Enumerable.Repeat(One(lowCandidates[1]), 299));
        crossed.AddRange(Enumerable.Repeat(One(highCandidates[1]), 299));
        var disabled = Select(crossed, FellegiSunterParameters.Default with { NoMatchAtOrBelow = null, MatchAtOrAbove = null });
        if (!disabled.OverlappingThresholds || disabled.Parameters.NoMatchAtOrBelow.HasValue || disabled.Parameters.MatchAtOrAbove.HasValue)
            throw new InvalidDataException("Incompatible margin thresholds must leave both bands disabled.");
    }

    private static void CheckWrongCaseVeto()
    {
        var customer = new ScreenedSubject(SubjectRole.Customer, null, ["Chang Wen-hua"], null, new PartialDate(1980, 5, 20),
            ["TW"], null, null, null, null, [], []);
        var date = new DateOnly(2026, 5, 20);
        FsPair Listed(string key, string name, string country, int truth, ConditionStatus sourceRead)
        {
            var profile = new SourceProfile(ProfileKey.Of(key), null, [name], [], [country], [], [], [], [], [], null, [], []);
            return new(profile, [], IdentityDecisionPolicy.Decide(new(customer, profile, [], date), IdentityRules.Default), truth,
                "Sanction", sourceRead, ConditionStatus.Hit, StrictGrade.OneError);
        }
        var missed = Listed("DJ:1", "Chang Wen-hua", "TW", 0, ConditionStatus.NotHit);
        var stranger = Listed("DJ:2", "Chang Wen-ming", "JP", 1, ConditionStatus.Hit);
        var test = new FsCase(customer, date, [missed, stranger]);
        var policy = VetoPolicy();
        VerifyVeto(test, stranger, policy);
    }

    private static void VerifyVeto(FsCase test, FsPair stranger, FellegiSunterParameters policy)
    {
        var concluded = stranger with { Identity = Decide(test, stranger, policy) };
        VerifySample([test with { Pairs = [concluded] }], policy, CancellationToken.None);
        var final = VetoWrongCases([test], policy, CancellationToken.None);
        if (test.Pairs.Max(Truth) != ScreeningAssessment.Hit ||
            test.Pairs.Max(p => Answer(p.SourceRead, p.Identity.Decision)) != ScreeningAssessment.Review ||
            !Decide(test, stranger, policy).ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch) ||
            final.NoMatchAtOrBelow != null || final.MatchAtOrAbove != 10)
            throw new InvalidDataException("A correct stranger rejection creating a wrong Case NO HIT must veto only the lower threshold.");
    }

    private static FellegiSunterParameters VetoPolicy() =>
        new FellegiSunterParameters
        {
            Version = "fs-case-veto-check",
            NoMatchAtOrBelow = -3,
            MatchAtOrAbove = 10,
            Levels = new Dictionary<string, FellegiSunterLevel>
            {
                ["NAME:PARTIAL_FAR"] = new(.125, .5),
                ["NATIONALITY:DIFFERENT"] = new(.125, .5)
            }
        }.Validated();
}
