using System.Security.Cryptography;
using System.Text;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.IdentityAdjudication.MatchWeights;

namespace Aml.MatchEval;

internal static partial class FsTrain
{
    private sealed class Training(Settings settings, Func<int, Func<FunnelPopulation, FunnelPopulation>>? world,
        bool keepTest, CancellationToken token)
    {
        private readonly List<object> intake = [];
        private readonly List<IReadOnlyList<FsCase>> testAttached = [];

        private async Task<IReadOnlyList<FsCase>> Bank(int seed, bool test)
        {
            var attached = await FsTrainingCases.Generate(seed, settings.Cases, settings.Profiles, token, world?.Invoke(seed));
            if (test && keepTest) testAttached.Add(attached);
            var bank = FsTrainingCases.BankPool(attached, seed);
            intake.Add(new
            {
                seed,
                attached = attached.Count,
                eligible = bank.Cases.Count,
                bank.UnknownIdentityExcluded,
                bank.SamePersonsOutsideNegative,
                bank.NoNearStrangerCases,
                bank.OutsideBankNegativeExcluded
            });
            return bank.Cases;
        }

        private async Task<(FsFit.Result Fitted, int Count)> Fit()
        {
            var fit = new FsFit();
            List<FsCase> training = [];
            foreach (int seed in settings.TrainingSeeds)
            {
                var attached = await FsTrainingCases.Generate(seed, settings.Cases, settings.Profiles, token, world?.Invoke(seed));
                var sample = FsTrainingCases.SingleList(attached, seed);
                training.AddRange(sample);
                Observe(fit, sample);
            }
            return (FsFit.FilterWeights(fit.Finish(settings.Minimum), training, token), training.Count);
        }

        private static void Observe(FsFit fit, IEnumerable<FsCase> sample)
        {
            foreach (var pair in sample.SelectMany(item => item.Pairs))
                fit.Observe(pair.IdentityTruth, pair.Identity);
        }

        private async Task<List<FsCase>> Generate(int[] cohort, bool test)
        {
            List<FsCase> rows = [];
            foreach (int seed in cohort)
                rows.AddRange(await Bank(seed, test));
            return rows;
        }

        private sealed record Cohort(FsFit.Result Fitted, int TrainingCases, List<FsCase> CalibrationCases,
            FsCalibration Calibration, FellegiSunterParameters Proposed, FsCase[] Test, FsExposureReport Exposure);

        internal async Task<Trained> Train()
        {
            var (fitted, trainingCases) = await Fit();
            var calibrationCases = await Generate(settings.CalibrationSeeds, false);
            var calibration = FsThresholds.Select(calibrationCases, fitted.Parameters, token);
            var proposed = calibration.Parameters with { Version = $"fs-synthetic-{settings.Version}" };
            var test = (await Generate(settings.TestSeeds, true)).ToArray();
            new Random(109).Shuffle(test);
            if (trainingCases == 0 || test.Length == 0)
                throw new InvalidDataException("No bank Cases available in a required cohort.");
            var testExposure = FsThresholds.ValidateExposure(test, proposed, token);
            var cohort = new Cohort(fitted, trainingCases, calibrationCases, calibration, proposed, test, testExposure);
            return Verify(cohort);
        }

        private Trained Verify(Cohort cohort)
        {
            var (_, _, _, _, proposed, test, testExposure) = cohort;
            bool Pass(FsExposure e, double limit) => e.Wrong == 0 && e.Upper95 <= limit && e.CaseUpper95 <= limit;
            var verified = proposed with
            {
                NoMatchAtOrBelow = Pass(testExposure.NoMatchSanction, .005) && Pass(testExposure.NoMatchOther, .01)
                    ? proposed.NoMatchAtOrBelow : null,
                MatchAtOrAbove = Pass(testExposure.Match, .01) ? proposed.MatchAtOrAbove : null
            };
            verified = FsThresholds.VetoWrongCases(test, verified, token);
            var json = verified.ToJson();
            var reloaded = FellegiSunterParameters.FromJson(json);
            var testWeights = FsFit.EffectiveWeights(test, reloaded, token);
            FsThresholds.VerifySample(test.Take(24).ToArray(), reloaded, token);
            var comparison = FsThresholds.Measure(test, reloaded, token);
            var extras = Extras(cohort, reloaded);
            token.ThrowIfCancellationRequested();
            byte[] bytes = Encoding.UTF8.GetBytes(json.ReplaceLineEndings("\n") + "\n");
            return new(reloaded, bytes, Report(cohort, reloaded, new(testWeights, comparison, bytes)), extras, testAttached);
        }

        private object? Extras(Cohort cohort, FellegiSunterParameters reloaded) => world == null ? null : new
        {
            calibration = FsTextWorld.GuardCombinations(cohort.CalibrationCases, cohort.Fitted.Parameters, token),
            test = FsTextWorld.GuardCombinations(cohort.Test, cohort.Fitted.Parameters, token),
            wrongCases = FsThresholds.WrongCases(cohort.Test, reloaded, token)
        };

        private sealed record Measurements(object Weights, object Comparison, byte[] Bytes);

        private sealed record TrainingReport(int[] trainingSeeds, int[] calibrationSeeds, int[] testSeeds,
            int casesPerSeed, int profiles, int minimum, int trainingCases, List<object> intake, int testCases,
            IReadOnlyList<FsFit.LevelEstimate> Levels, FsExposure NoMatchSanction, FsExposure NoMatchOther, FsExposure Match,
            double? ProposedLower, double? ProposedUpper, bool OverlappingThresholds, double? calibrationLower,
            double? calibrationUpper, FsExposureReport testExposure, object testWeights, int MinimumNegativeGroups,
            double InformativeNegativeWeight, double? NoMatchAtOrBelow, double? MatchAtOrAbove, object comparison,
            string parameterSha256);

        private TrainingReport Report(Cohort cohort, FellegiSunterParameters reloaded, Measurements measurements)
        {
            var (fitted, trainingCases, _, calibration, proposed, test, testExposure) = cohort;
            return new(settings.TrainingSeeds, settings.CalibrationSeeds, settings.TestSeeds, settings.Cases,
                settings.Profiles, settings.Minimum, trainingCases, intake, test.Length, fitted.Levels,
                calibration.NoMatchSanction, calibration.NoMatchOther, calibration.Match,
                calibration.ProposedLower, calibration.ProposedUpper, calibration.OverlappingThresholds,
                proposed.NoMatchAtOrBelow, proposed.MatchAtOrAbove, testExposure, measurements.Weights,
                reloaded.MinimumNegativeGroups, reloaded.InformativeNegativeWeight, reloaded.NoMatchAtOrBelow,
                reloaded.MatchAtOrAbove, measurements.Comparison, Convert.ToHexStringLower(SHA256.HashData(measurements.Bytes)));
        }
    }
}
