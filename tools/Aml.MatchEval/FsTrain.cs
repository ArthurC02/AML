using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.IdentityAdjudication.MatchWeights;

namespace Aml.MatchEval;

internal static class FsTrain
{
    private sealed record Trained(FellegiSunterParameters Parameters, byte[] Bytes, object Report, object? Extras,
        IReadOnlyList<IReadOnlyList<FsCase>> TestAttached);

    internal static async Task CheckReleasedSet(CancellationToken token)
    {
        await CheckSet(FsFit.Version, "8a7040df721b5c1bea12fbea1f29a5317f4177147f65230728f1ffcf1b66c322", null, token);
        // The second set was trained on the text world at the delivered error setting: its sample carries that text.
        var text = FsTextSettings.Load(FsTextSettings.DefaultPath);
        await CheckSet("fs-synthetic-2", "209c59ba04063effab7ecf09b797601b97e98735e26ad25725759e50a8dd70b9",
            FsTextWorld.For(401, text, text.Errors.Settings[text.Errors.Deliver], new()), token);
    }

    private static async Task CheckSet(string version, string releaseHash, Func<FunnelPopulation, FunnelPopulation>? world, CancellationToken token)
    {
        var file = Path.Combine(AppContext.BaseDirectory, version + ".json");
        var bytes = await File.ReadAllBytesAsync(file, token);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != releaseHash)
            throw new InvalidDataException("The packaged FS parameters differ from the verified release.");
        var released = FellegiSunterParameters.FromJson(Encoding.UTF8.GetString(bytes));
        if (released.Version != version)
            throw new InvalidDataException("The packaged parameter version differs from the file name.");
        var cases = await FsTrainingCases.Generate(401, 100, 250, token, world);
        if (cases.Count == 0) throw new InvalidDataException("The FS parity fixture produced no attached Cases.");
        FsThresholds.VerifySample(cases, released, token);
    }

    internal static async Task<object> RunAsync(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        if (!options.TryGetValue("out", out var directory))
            throw new ArgumentException("fs-train needs an output directory.");

        int Positive(string key, string fallback)
        {
            int value = int.Parse(options.GetValueOrDefault(key, fallback), CultureInfo.InvariantCulture);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            return value;
        }

        int[] Seeds(string key, string fallback) => options.GetValueOrDefault(key, fallback)
            .Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();

        int cases = Positive("cases", "5000"), profiles = Positive("profiles", "12000"), minimum = Positive("minimum", "5");
        int version = Positive("version", "1");
        var trainingSeeds = Seeds("trainingSeeds", "101,102,103");
        var calibrationSeeds = Seeds("calibrationSeeds", "201,202,203");
        var testSeeds = Seeds("testSeeds", "301,302,303");
        int[] seeds = [.. trainingSeeds, .. calibrationSeeds, .. testSeeds];
        if (seeds.Distinct().Count() != seeds.Length)
            throw new ArgumentException("Seeds must be distinct within and across all three cohorts.");

        if (!options.TryGetValue("text", out var textPath))
        {
            var run = await Train(null, false);
            await Write(run.Parameters.Version, run.Bytes);
            return run.Report;
        }

        // The text world (handoff 110): one full training per error setting, the delivered set from the named one.
        var text = FsTextSettings.Load(textPath);
        List<object> settings = [];
        Trained? delivered = null;
        foreach (var (name, rate) in text.Errors.Settings.OrderBy(s => s.Value))
        {
            var stats = new FsTextStats();
            var run = await Train(seed => FsTextWorld.For(seed, text, rate, stats), name == text.Errors.Deliver);
            settings.Add(new
            {
                setting = name,
                errorRate = rate,
                text = stats,
                run.Parameters.NoMatchAtOrBelow,
                run.Parameters.MatchAtOrAbove,
                guardsAndWrongCases = run.Extras,
                report = run.Report
            });
            if (name == text.Errors.Deliver) delivered = run;
        }
        // The delivered set where the world carries no added text (the 109 world), on the same independent test seeds.
        List<IReadOnlyList<FsCase>> plainAttached = [];
        List<FsCase> plainPool = [];
        foreach (int seed in testSeeds)
        {
            var attached = await FsTrainingCases.Generate(seed, cases, profiles, token);
            plainAttached.Add(attached);
            plainPool.AddRange(FsTrainingCases.BankPool(attached, seed).Cases);
        }
        var plain = plainPool.ToArray();
        new Random(109).Shuffle(plain);
        var plainWorld = new
        {
            testCases = plain.Length,
            comparison = FsThresholds.Measure(plain, delivered!.Parameters, token),
            wrongCases = FsThresholds.WrongCases(plain, delivered.Parameters, token)
        };
        var sourceReadChanges = FsTextWorld.SourceReadChanges(delivered.TestAttached, plainAttached);
        token.ThrowIfCancellationRequested();
        await Write(delivered.Parameters.Version, delivered.Bytes);
        return new
        {
            textSettings = text,
            delivered = text.Errors.Deliver,
            settings,
            plainWorld,
            sourceReadChanges,
            parameterSha256 = Convert.ToHexStringLower(SHA256.HashData(delivered.Bytes))
        };

        async Task Write(string version, byte[] bytes)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, version + ".json");
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, token);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }

        // One full training, calibration and test on the generated world, changed by world(seed) where given.
        async Task<Trained> Train(Func<int, Func<FunnelPopulation, FunnelPopulation>>? world, bool keepTest)
        {
            List<object> intake = [];
            List<IReadOnlyList<FsCase>> testAttached = [];
            async Task<IReadOnlyList<FsCase>> Bank(int seed, bool test)
            {
                var attached = await FsTrainingCases.Generate(seed, cases, profiles, token, world?.Invoke(seed));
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

            var fit = new FsFit();
            List<FsCase> training = [];
            foreach (int seed in trainingSeeds)
            {
                var attached = await FsTrainingCases.Generate(seed, cases, profiles, token, world?.Invoke(seed));
                var sample = FsTrainingCases.SingleList(attached, seed);
                training.AddRange(sample);
                foreach (var item in sample)
                    foreach (var pair in item.Pairs)
                        fit.Observe(pair.IdentityTruth, pair.Identity);
            }
            var fitted = FsFit.FilterWeights(fit.Finish(minimum), training, token);
            int trainingCases = training.Count;
            training.Clear();
            async Task<List<FsCase>> Generate(int[] cohort, bool test)
            {
                List<FsCase> rows = [];
                foreach (int seed in cohort)
                    rows.AddRange(await Bank(seed, test));
                return rows;
            }

            var calibrationCases = await Generate(calibrationSeeds, false);
            var calibration = FsThresholds.Select(calibrationCases, fitted.Parameters, token);
            var proposed = calibration.Parameters with { Version = $"fs-synthetic-{version}" };
            var test = (await Generate(testSeeds, true)).ToArray();
            // Mix takes a prefix of each truth stratum. Shuffle across seeds so a low
            // target share does not always take its positives from the first seed.
            new Random(109).Shuffle(test);
            if (trainingCases == 0 || test.Length == 0)
                throw new InvalidDataException("No bank Cases available in a required cohort.");
            var testExposure = FsThresholds.ValidateExposure(test, proposed, token);
            bool Pass(FsExposure e, double limit) => e.Wrong == 0 && e.Upper95 <= limit && e.CaseUpper95 <= limit;
            // A failure on independent seeds can only disable a side. Never search those seeds for another cut.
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
            // The text world also says which terms brought pairs to each guard and what each wrong Case was.
            object? extras = world == null ? null : new
            {
                calibration = FsTextWorld.GuardCombinations(calibrationCases, fitted.Parameters, token),
                test = FsTextWorld.GuardCombinations(test, fitted.Parameters, token),
                wrongCases = FsThresholds.WrongCases(test, reloaded, token)
            };
            token.ThrowIfCancellationRequested();

            byte[] bytes = Encoding.UTF8.GetBytes(json.ReplaceLineEndings("\n") + "\n");
            return new(reloaded, bytes, new
            {
                trainingSeeds,
                calibrationSeeds,
                testSeeds,
                casesPerSeed = cases,
                profiles,
                minimum,
                trainingCases,
                intake,
                testCases = test.Length,
                fitted.Levels,
                calibration.NoMatchSanction,
                calibration.NoMatchOther,
                calibration.Match,
                calibration.ProposedLower,
                calibration.ProposedUpper,
                calibration.OverlappingThresholds,
                calibrationLower = proposed.NoMatchAtOrBelow,
                calibrationUpper = proposed.MatchAtOrAbove,
                testExposure,
                testWeights,
                reloaded.MinimumNegativeGroups,
                reloaded.InformativeNegativeWeight,
                reloaded.NoMatchAtOrBelow,
                reloaded.MatchAtOrAbove,
                comparison,
                parameterSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes))
            }, extras, testAttached);
        }
    }
}
