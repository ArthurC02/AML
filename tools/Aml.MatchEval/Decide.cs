using System.Globalization;
using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;

namespace Aml.MatchEval;

internal static class Decide
{
    private static readonly DateOnly AsOf = SyntheticAssumptions.Default.AsOf;

    private sealed class FuzzyState(int[] tops, Dictionary<ProfileId, SourceProfile> profiles,
        Dictionary<ProfileId, IReadOnlyList<NewsItem>> news, Dictionary<string, CandidateTruth> truthByKey)
    {
        internal ProfileIndex Index { get; } = new(profiles.Values);
        internal Dictionary<ProfileId, SourceProfile> Profiles { get; } = profiles;
        internal Dictionary<ProfileId, IReadOnlyList<NewsItem>> News { get; } = news;
        internal Dictionary<string, CandidateTruth> TruthByKey { get; } = truthByKey;
        internal List<Observation> Baseline { get; } = [];
        internal Dictionary<int, List<Observation>> Added { get; } = tops.ToDictionary(n => n, _ => new List<Observation>());
        internal Dictionary<int, List<int>> Sizes { get; } = tops.ToDictionary(n => n, _ => new List<int>());
        internal Dictionary<int, int> Capped { get; } = tops.ToDictionary(n => n, _ => 0);
    }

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
        SyntheticMeasure.Run(cases, AsOf).Select(pair => Observe(pair.Alert ?? throw new InvalidDataException("Synthetic pair was not evaluated."),
            pair.Truth.SamePerson, pair.Score?.Total));

    internal static Observation Observe(AlertResult alert, bool? same, decimal? score) =>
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

    private static object Fuzzy(IReadOnlyList<SyntheticCase> cases, IReadOnlyDictionary<string, string> options)
    {
        var tops = options.GetValueOrDefault("top", "5,10,20").Split(',')
            .Select(t => int.Parse(t, CultureInfo.InvariantCulture)).Distinct().Order().ToArray();
        if (tops.Any(t => t < 1)) throw new ArgumentException("Top must be positive.");
        var inputs = cases.Select(c => TxtCaseReader.ReadFiles(c.Files)).ToArray();
        var state = new FuzzyState(tops, inputs.SelectMany(c => c.Profiles).ToDictionary(),
            inputs.SelectMany(c => c.NewsByProfileId).ToDictionary(),
            cases.SelectMany(c => c.Candidates).ToDictionary(t => t.ProfileKey, StringComparer.Ordinal));
        for (int i = 0; i < cases.Count; i++)
            EvaluateFuzzyCase(state, tops, inputs[i], cases[i]);
        return FormatFuzzy(tops, state);
    }

    private sealed record FuzzyCase(CaseInput Input, IReadOnlyList<RetrievedProfile> Original,
        HashSet<string> OriginalKeys, HashSet<string> SameKeys, Dictionary<string, Observation> Evaluated);

    private static void EvaluateFuzzyCase(FuzzyState state, int[] tops, CaseInput input, SyntheticCase syntheticCase)
    {
        var sameKeys = syntheticCase.Candidates.Where(t => t.SamePerson).Select(t => t.ProfileKey).ToHashSet(StringComparer.Ordinal);
        var original = state.Index.Candidates(input.Subject.Names, IdentityDecisionPolicy.SearchIdentifications(input.Subject), organisations: input.Subject.IsEntity);
        var originalKeys = original.Select(c => c.ProfileKey.ToString()).ToHashSet(StringComparer.Ordinal);
        var fuzzyCase = new FuzzyCase(input, original, originalKeys, sameKeys, new Dictionary<string, Observation>(StringComparer.Ordinal));
        foreach (var n in tops)
            EvaluateFuzzyTop(state, fuzzyCase, n);
        state.Baseline.AddRange(original.Take(ProfileIndex.MaxCandidates).Select(c => fuzzyCase.Evaluated[c.ProfileKey.ToString()]));
    }

    private static void EvaluateFuzzyTop(FuzzyState state, FuzzyCase c, int n)
    {
        var hits = c.Input.Subject.Names.SelectMany(name => state.Index.Search(name, n)).OrderByDescending(x => x.Score ?? double.MaxValue).DistinctBy(x => x.ProfileKey).ToArray();
        var searched = hits.Take(Math.Max(n, hits.Count(x => x.Score is null)));
        var combined = c.Original.Concat(searched.Where(x => !c.OriginalKeys.Contains(x.ProfileKey.ToString()))).ToArray();
        var admitted = combined.Take(ProfileIndex.MaxCandidates).ToArray();
        state.Sizes[n].Add(admitted.Length);
        state.Capped[n] += combined.Length - admitted.Length;
        var unseen = admitted.Where(x => !c.Evaluated.ContainsKey(x.ProfileKey.ToString())).ToArray();
        if (unseen.Length > 0)
            EvaluateUnseen(state, c, unseen);
        state.Added[n].AddRange(admitted.Where(x => !c.OriginalKeys.Contains(x.ProfileKey.ToString())).Select(x => c.Evaluated[x.ProfileKey.ToString()]));
    }

    private static void EvaluateUnseen(FuzzyState state, FuzzyCase c, RetrievedProfile[] unseen)
    {
        var searched = c.Input with
        {
            Rows = [],
            Profiles = state.Profiles,
            NewsByProfileId = state.News,
            Retrieved = new(1, unseen)
        };
        var analysis = CaseAnalyzer.Analyze(searched, AsOf, CaseLoad.Stages(searched), IdentityRules.Default);
        foreach (var alert in analysis.Alerts)
        {
            var key = alert.Profile.ProfileKey.ToString();
            c.Evaluated.Add(key, Observe(alert, c.SameKeys.Contains(key), SyntheticMeasure.Score(state.TruthByKey[key], alert.Identity).Total));
        }
    }

    private static object FormatFuzzy(int[] tops, FuzzyState state) => new
    {
        baseline = Metrics.Summarize(state.Baseline),
        byTop = tops.Select(top => new
        {
            top,
            meanCandidates = Math.Round(state.Sizes[top].Average(), 4),
            maxCandidates = state.Sizes[top].Max(),
            cappedPairs = state.Capped[top],
            addedSame = state.Added[top].Count(x => x.Same == true),
            addedDifferent = state.Added[top].Count(x => x.Same == false),
            added = Metrics.Summarize(state.Added[top]),
            combined = Metrics.Summarize(state.Baseline.Concat(state.Added[top]))
        }).ToArray()
    };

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
