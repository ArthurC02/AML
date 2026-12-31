using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Infra.IdentityAdjudication.MatchWeights;

namespace Aml.MatchEval;

internal static partial class FsTrain
{
    private sealed record Trained(FellegiSunterParameters Parameters, byte[] Bytes, object Report, object? Extras,
        IReadOnlyList<IReadOnlyList<FsCase>> TestAttached);

    internal static async Task CheckReleasedSet(CancellationToken token)
    {
        await CheckSet(FsFit.Version, "9205d175d404f0a7c9aa6c2d771c34ac878b9497880e45fdc09b0b6c0e396650", null, token);
        var text = FsTextSettings.Load(FsTextSettings.DefaultPath);
        await CheckSet("fs-synthetic-2", "789f619b48a471914406f7a6e8a6d05ba62cf08046b5497290246012d6270129",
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

    private sealed record Settings(string Directory, int Cases, int Profiles, int Minimum, int Version,
        int[] TrainingSeeds, int[] CalibrationSeeds, int[] TestSeeds);

    internal static int[] Seeds(IReadOnlyDictionary<string, string> options, string key, string fallback) =>
        options.GetValueOrDefault(key, fallback).Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();

    private static Settings Read(IReadOnlyDictionary<string, string> options)
    {
        if (!options.TryGetValue("out", out var directory))
            throw new ArgumentException("fs-train needs an output directory.");

        int Positive(string key, string fallback)
        {
            int value = int.Parse(options.GetValueOrDefault(key, fallback), CultureInfo.InvariantCulture);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            return value;
        }

        int cases = Positive("cases", "5000"), profiles = Positive("profiles", "12000"), minimum = Positive("minimum", "5");
        int version = Positive("version", "1");
        var trainingSeeds = Seeds(options, "trainingSeeds", "101,102,103");
        var calibrationSeeds = Seeds(options, "calibrationSeeds", "201,202,203");
        var testSeeds = Seeds(options, "testSeeds", "301,302,303");
        int[] seeds = [.. trainingSeeds, .. calibrationSeeds, .. testSeeds];
        if (seeds.Distinct().Count() != seeds.Length)
            throw new ArgumentException("Seeds must be distinct within and across all three cohorts.");
        return new(directory, cases, profiles, minimum, version, trainingSeeds, calibrationSeeds, testSeeds);
    }

    internal static async Task<object> RunAsync(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        var settings = Read(options);
        if (options.TryGetValue("text", out var path))
            return await TrainText(settings, FsTextSettings.Load(path), token);
        var run = await new Training(settings, null, false, token).Train();
        await Write(settings.Directory, run, token);
        return run.Report;
    }

    private static async Task<object> TrainText(Settings options, FsTextSettings text, CancellationToken token)
    {
        List<object> settings = [];
        Trained? delivered = null;
        foreach (var (name, rate) in text.Errors.Settings.OrderBy(s => s.Value))
        {
            var stats = new FsTextStats();
            var run = await new Training(options, seed => FsTextWorld.For(seed, text, rate, stats),
                name == text.Errors.Deliver, token).Train();
            settings.Add(Setting(new(name, rate, stats), run));
            if (name == text.Errors.Deliver) delivered = run;
        }
        return await Deliver(options, (text, settings, delivered!), token);
    }

    private static async Task<object> Deliver(Settings options, (FsTextSettings Text, List<object> Settings, Trained Run) result, CancellationToken token)
    {
        var (text, settings, delivered) = result;
        var (plainWorld, sourceReadChanges) = await ComparePlain(options, delivered, token);
        token.ThrowIfCancellationRequested();
        await Write(options.Directory, delivered, token);
        return new
        {
            textSettings = text,
            delivered = text.Errors.Deliver,
            settings,
            plainWorld,
            sourceReadChanges,
            parameterSha256 = Convert.ToHexStringLower(SHA256.HashData(delivered.Bytes))
        };
    }

    private sealed record ErrorSetting(string Name, double Rate, FsTextStats Stats);

    private static object Setting(ErrorSetting error, Trained run) =>
        new
        {
            setting = error.Name,
            errorRate = error.Rate,
            text = error.Stats,
            run.Parameters.NoMatchAtOrBelow,
            run.Parameters.MatchAtOrAbove,
            guardsAndWrongCases = run.Extras,
            report = run.Report
        };

    private static async Task<(object Plain, object Changes)> ComparePlain(Settings settings, Trained delivered, CancellationToken token)
    {
        List<IReadOnlyList<FsCase>> plainAttached = [];
        List<FsCase> plainPool = [];
        foreach (int seed in settings.TestSeeds)
        {
            var attached = await FsTrainingCases.Generate(seed, settings.Cases, settings.Profiles, token);
            plainAttached.Add(attached);
            plainPool.AddRange(FsTrainingCases.BankPool(attached, seed).Cases);
        }
        var plain = plainPool.ToArray();
        new Random(109).Shuffle(plain);
        var plainWorld = new
        {
            testCases = plain.Length,
            comparison = FsThresholds.Measure(plain, delivered.Parameters, token),
            wrongCases = FsThresholds.WrongCases(plain, delivered.Parameters, token)
        };
        var sourceReadChanges = FsTextWorld.SourceReadChanges(delivered.TestAttached, plainAttached);
        return (plainWorld, sourceReadChanges);
    }

    private static async Task Write(string directory, Trained run, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, run.Parameters.Version + ".json");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, run.Bytes, token);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
