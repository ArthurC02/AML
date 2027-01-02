using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;

namespace Aml.MatchEval;

internal static class Decide
{
    private static readonly DateOnly AsOf = SyntheticAssumptions.Default.AsOf;

    public static object Run(string command, IReadOnlyDictionary<string, string> options)
    {
        if (command == "case") return FromFolders(options);
        var selected = options.GetValueOrDefault("set", "all");
        string[] sets = selected == "all" ? ["synthetic", "adversarial", "realshape"] : [selected];
        var seed = int.Parse(options.GetValueOrDefault("seed", SyntheticAssumptions.Default.Seed.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        return sets.Select(set =>
        {
            var cases = Cases(set, seed);
            return new { set, cases = cases.Count, result = Metrics.Summarize(Measure(cases)) };
        }).ToArray();
    }

    internal static IReadOnlyList<SyntheticCase> Cases(string set, int seed) => set switch
    {
        "synthetic" => SyntheticCaseGenerator.Generate(SyntheticAssumptions.Default with { Seed = seed }),
        "adversarial" => SyntheticCaseGenerator.Adversarial(),
        "realshape" => SyntheticCaseGenerator.RealShape().Select(c => c.Case).ToArray(),
        _ => throw new ArgumentException("Unknown set.")
    };

    private static IEnumerable<Observation> Measure(IReadOnlyList<SyntheticCase> cases) =>
        SyntheticMeasure.Run(cases, AsOf).Select(pair => Observe(pair.Alert ?? throw new InvalidDataException("Synthetic pair was not evaluated."),
            pair.Truth.SamePerson, pair.Score?.Total));

    internal static Observation Observe(Alert alert, bool? same, decimal? score) =>
        new(same, alert.Identity.Decision switch
        {
            IdentityDecision.Match => "MATCH",
            IdentityDecision.NoMatch => "NO_MATCH",
            IdentityDecision.Review or IdentityDecision.ProbableMatch => "REVIEW",
            _ => throw new InvalidDataException("Unknown identity decision.")
        }, score, alert.Identity.ReasonCodes[0], alert.Identity.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport));

    internal static void SelfCheck()
    {
        var observations = Measure(SyntheticCaseGenerator.Generate()).ToArray();
        if (observations.Length != 359 || observations.Count(x => x.Decision != "REVIEW") != 133 ||
            observations.Any(x => x.Same == true && x.Decision == "NO_MATCH" || x.Same == false && x.Decision == "MATCH"))
            throw new InvalidDataException("The synthetic identity baseline has changed.");
    }

    private static object FromFolders(IReadOnlyDictionary<string, string> options)
    {
        if (!options.TryGetValue("dir", out var root) || !Directory.Exists(root)) throw new ArgumentException("Provide a Case directory.");
        var date = options.TryGetValue("asOf", out var asOf)
            ? DateOnly.ParseExact(asOf, "yyyy-MM-dd", CultureInfo.InvariantCulture) : AsOf;
        var output = options.TryGetValue("out", out var destination) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination)) : null;
        var pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] folders = IsExport(root) ? [root] : Directory.GetDirectories(root)
            .Where(folder => !string.Equals(Path.GetFullPath(folder), output, pathComparison) || IsExport(folder))
            .Order(StringComparer.Ordinal).ToArray();
        if (folders.Length == 0) throw new InvalidDataException("No Case folders.");
        var rows = new List<Observation>();
        int withTruth = 0, notEvaluated = 0;
        foreach (var folder in folders)
            notEvaluated += ReadFolder(folder, date, rows, ref withTruth);
        return new { cases = folders.Length, withTruth, notEvaluated, result = Metrics.Summarize(rows) };
    }

    private static int ReadFolder(string folder, DateOnly date, List<Observation> rows, ref int withTruth)
    {
        var files = Directory.GetFiles(folder).Where(f => !string.Equals(Path.GetFileName(f), "truth.json", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
        var input = TxtCaseReader.ReadFiles(files);
        var analysis = CaseAnalyzer.Analyze(input, date, CaseLoad.Stages(input), IdentityRules.Default);
        var truthFile = Path.Combine(folder, "truth.json");
        Dictionary<string, bool>? truth = File.Exists(truthFile) ? ValidateTruth(truthFile, analysis, ref withTruth) : null;
        foreach (var alert in analysis.Alerts)
        {
            var score = ScoringRule.Identity(alert.Identity, !string.Equals(alert.Profile.RecordType, "Person", StringComparison.OrdinalIgnoreCase));
            rows.Add(Observe(alert, truth?[alert.Profile.ProfileKey.ToString()], score.Total));
        }
        return analysis.NotEvaluatedProfiles.Count;
    }

    private static Dictionary<string, bool> ValidateTruth(string truthFile, CaseAnalysis analysis, ref int withTruth)
    {
        var truth = ReadTruth(truthFile);
        if (!truth.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(analysis.Alerts.Select(a => a.Profile.ProfileKey.ToString())))
            throw new InvalidDataException("Truth keys must match evaluated pairs.");
        withTruth++;
        return truth;
    }

    private static bool IsExport(string root) => Directory.EnumerateFiles(root).Any(f =>
        Path.GetFileName(f).StartsWith("案件資訊", StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, bool> ReadTruth(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var truth = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
            if (!truth.TryAdd(entry.Name, entry.Value.GetBoolean()))
                throw new InvalidDataException("Duplicate key in truth file.");
        return truth;
    }
}
