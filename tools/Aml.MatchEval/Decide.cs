using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Retrieval;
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
            return new { set, cases = cases.Count, result = command == "fuzzy" ? Fuzzy(cases, options) : Metrics.Summarize(Measure(cases)) };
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
        SyntheticMeasure.Run(cases, AsOf).Select(pair => Observe(pair.Hit ?? throw new InvalidDataException("Synthetic pair was not evaluated."),
            pair.Truth.SamePerson, pair.Score?.Total));

    internal static Observation Observe(HitResult hit, bool? same, decimal? score) =>
        new(same, hit.Identity.Decision switch
        {
            IdentityDecision.Match => "MATCH",
            IdentityDecision.NoMatch => "NO_MATCH",
            IdentityDecision.Review or IdentityDecision.ProbableMatch => "REVIEW",
            _ => throw new InvalidDataException("Unknown identity decision.")
        }, score, hit.Identity.ReasonCodes[0], hit.Identity.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport));

    internal static void SelfCheck()
    {
        var observations = Measure(SyntheticCaseGenerator.Generate()).ToArray();
        if (observations.Length != 359 || observations.Count(x => x.Decision != "REVIEW") != 133 ||
            observations.Any(x => x.Same == true && x.Decision == "NO_MATCH" || x.Same == false && x.Decision == "MATCH"))
            throw new InvalidDataException("The synthetic identity baseline has changed.");
    }

    private static object Fuzzy(IReadOnlyList<SyntheticCase> cases, IReadOnlyDictionary<string, string> options)
    {
        var tops = options.GetValueOrDefault("top", "5,10,20").Split(',')
            .Select(t => int.Parse(t, CultureInfo.InvariantCulture)).Distinct().Order().ToArray();
        if (tops.Any(t => t < 1)) throw new ArgumentException("Top must be positive.");
        var inputs = cases.Select(c => TxtCaseReader.ReadFiles(c.Files)).ToArray();
        var profiles = inputs.SelectMany(c => c.Profiles).ToDictionary(StringComparer.Ordinal);
        var news = inputs.SelectMany(c => c.NewsByProfileId).ToDictionary(StringComparer.Ordinal);
        var truthByKey = cases.SelectMany(c => c.Candidates).ToDictionary(t => t.ProfileKey, StringComparer.Ordinal);
        var index = new ProfileIndex(profiles.Values);
        var baseline = new List<Observation>();
        var added = tops.ToDictionary(n => n, _ => new List<Observation>());
        var sizes = tops.ToDictionary(n => n, _ => new List<int>());
        var capped = tops.ToDictionary(n => n, _ => 0);
        for (int i = 0; i < cases.Count; i++)
        {
            var input = inputs[i];
            var sameKeys = cases[i].Candidates.Where(t => t.SamePerson).Select(t => t.ProfileKey).ToHashSet(StringComparer.Ordinal);
            var original = ListSearch.Candidates(index, input.Subject, IdentityDecisionPolicy.SearchDocuments(input.Subject));
            var originalKeys = original.Select(c => c.ProfileKey.ToString()).ToHashSet(StringComparer.Ordinal);
            var evaluated = new Dictionary<string, Observation>(StringComparer.Ordinal);
            foreach (var n in tops)
            {
                var combined = original.Concat(index.Search(input.Subject.Names, n).Where(c => !originalKeys.Contains(c.ProfileKey.ToString()))).ToArray();
                var admitted = combined.Take(ProfileIndex.MaxCandidates).ToArray();
                sizes[n].Add(admitted.Length);
                capped[n] += combined.Length - admitted.Length;
                var unseen = admitted.Where(c => !evaluated.ContainsKey(c.ProfileKey.ToString())).ToArray();
                if (unseen.Length > 0)
                {
                    var analysis = CaseAnalyzer.Analyze(input with
                    {
                        Rows = [],
                        Profiles = profiles,
                        NewsByProfileId = news,
                        Retrieved = ListSearch.Of(1, unseen)
                    }, asOf: AsOf);
                    foreach (var hit in analysis.Hits)
                    {
                        var key = hit.Profile.ProfileKey.ToString();
                        evaluated.Add(key, Observe(hit, sameKeys.Contains(key), SyntheticMeasure.Score(truthByKey[key], hit.Identity).Total));
                    }
                }
                added[n].AddRange(admitted.Where(c => !originalKeys.Contains(c.ProfileKey.ToString())).Select(c => evaluated[c.ProfileKey.ToString()]));
            }
            baseline.AddRange(original.Take(ProfileIndex.MaxCandidates).Select(c => evaluated[c.ProfileKey.ToString()]));
        }
        return new
        {
            baseline = Metrics.Summarize(baseline),
            byTop = tops.Select(top => new
            {
                top,
                meanCandidates = Math.Round(sizes[top].Average(), 4),
                maxCandidates = sizes[top].Max(),
                cappedPairs = capped[top],
                addedSame = added[top].Count(x => x.Same == true),
                addedDifferent = added[top].Count(x => x.Same == false),
                added = Metrics.Summarize(added[top]),
                combined = Metrics.Summarize(baseline.Concat(added[top]))
            }).ToArray()
        };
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
        {
            var files = Directory.GetFiles(folder).Where(f => !string.Equals(Path.GetFileName(f), "truth.json", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
            var input = TxtCaseReader.ReadFiles(files);
            var analysis = CaseAnalyzer.Analyze(input, asOf: date);
            var truthFile = Path.Combine(folder, "truth.json");
            Dictionary<string, bool>? truth = null;
            if (File.Exists(truthFile))
            {
                truth = ReadTruth(truthFile);
                if (!truth.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(analysis.Hits.Select(h => h.Profile.ProfileKey.ToString())))
                    throw new InvalidDataException("Truth keys must match evaluated pairs.");
                withTruth++;
            }
            foreach (var hit in analysis.Hits)
            {
                var score = ScoringRule.Identity(hit.Identity, !string.Equals(hit.Profile.RecordType, "Person", StringComparison.OrdinalIgnoreCase),
                    ScoringPolicy.Proposed);
                rows.Add(Observe(hit, truth?[hit.Profile.ProfileKey.ToString()], score.Total));
            }
            notEvaluated += analysis.NotEvaluatedProfiles.Count;
        }
        return new { cases = folders.Length, withTruth, notEvaluated, result = Metrics.Summarize(rows) };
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
