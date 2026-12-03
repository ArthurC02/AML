using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static class ReviewLoad
{
    private static readonly string[] Variants = ["one", "one-no-day", "two"];
    private static readonly double[] Uppers = [.1, .01];
    private static readonly bool[] Guards = [true, false];
    private sealed record Candidate(LayerPair Route, ThirdPair Pair, bool Findable, double Cost);

    private static bool Keep(Candidate c, int v) => c.Route.Document || c.Route.Strict >= StrictGrade.OneError ||
        v != 1 && c.Route.DayFragment || v == 2 && c.Route.Strict == StrictGrade.TwoErrors;

    private sealed class Screen
    {
        internal int Cases, Findable, Kept, Candidates, Different, DifferentKept, AtL1;
        internal readonly SortedDictionary<string, int> Misses = new();
        internal int OldUnrelated, OldUnrelatedSame, OldUnrelatedWrongNo;
        internal double Milliseconds;
        internal double Recall => Findable == 0 ? 1 : (double)Kept / Findable;
        internal object Report() => new
        {
            Cases,
            Findable,
            Kept,
            AtL1,
            Different,
            DifferentKept,
            Candidates,
            OldUnrelated,
            OldUnrelatedSame,
            OldUnrelatedWrongNo,
            recall = FunnelSample.Ratio(Kept, Findable),
            differentRemoved = FunnelSample.Ratio(Different - DifferentKept, Different),
            candidatesPerCase = FunnelSample.Ratio(Candidates, Cases),
            Misses
        };
    }

    private sealed class GuardChanges
    {
        public int SameMatchLost { get; private set; }
        public int SameMatchGained { get; private set; }
        public int WrongMatchPrevented { get; private set; }
        public int WrongMatchIntroduced { get; private set; }
        internal void Add(ThirdPair p, string guarded, string free)
        {
            if (guarded == free || p.Truth == 3) return;
            if (free == "MATCH") { if (p.Truth == 0) SameMatchLost++; else WrongMatchPrevented++; }
            if (guarded == "MATCH") { if (p.Truth == 0) SameMatchGained++; else WrongMatchIntroduced++; }
        }
    }

    private sealed class Distribution
    {
        public int All { get; private set; }
        public int Same { get; private set; }
        public double Min { get; private set; } = 1;
        public double Max { get; private set; }
        private double sum;
        public double Mean => sum / All;
        internal void Add(ThirdPair p)
        {
            All++;
            if (p.Truth == 0) Same++;
            Min = Math.Min(Min, p.Posterior);
            Max = Math.Max(Max, p.Posterior);
            sum += p.Posterior;
        }
    }

    private static T Bucket<T>(Dictionary<string, T> store, string key) where T : new()
    {
        if (!store.TryGetValue(key, out var b)) store[key] = b = new();
        return b;
    }

    private static void Tally(ThirdExperiment.Counts counts, int available, ThirdPair[] pairs, string[] labels)
    {
        counts.Cases++;
        counts.AvailableSame += available;
        if (labels.Length == 0) counts.EmptyCases++;
        else if (labels.All(x => x == "NO_MATCH")) counts.OnlyNoMatchCases++;
        for (int i = 0; i < pairs.Length; i++) counts.Add(pairs[i].Truth, labels[i], pairs[i].ChangedName, false, pairs[i].FaintOnly);
    }

    private static object Outcome(ThirdExperiment.Counts c) => new
    {
        c.Cases,
        c.AvailableSame,
        c.Found,
        c.TrueMatch,
        c.Matches,
        c.NoMatches,
        c.Reviews,
        c.EmptyCases,
        c.WrongMatch,
        c.WrongNo,
        c.LabelledMatch,
        c.LabelledNo,
        sameMatchShare = FunnelSample.Ratio(c.TrueMatch, c.Found),
        trueMatchAmongAvailable = FunnelSample.Ratio(c.TrueMatch, c.AvailableSame),
        reviewsPerCase = FunnelSample.Ratio(c.Reviews, c.Cases),
        wrongMatchUpper95 = c.LabelledMatch == 0 ? (double?)null : FunnelCuts.ErrorUpper95(c.WrongMatch, c.LabelledMatch),
        wrongNoUpper95 = c.LabelledNo == 0 ? (double?)null : FunnelCuts.ErrorUpper95(c.WrongNo, c.LabelledNo)
    };

    internal static object Run(IReadOnlyList<FunnelPopulation> populations, FunnelPopulation training, Layers.Frequencies frequencies,
        JsonElement cfg, JsonElement settings, JsonElement? model, string source, string density, int seed, int profiles,
        double dependence, string digest, string? tableHash, object? populationAudit, CancellationToken token)
    {
        int size = populations.Select(p => p.Profiles.Count).Distinct().Single();
        var prior = size / cfg.GetProperty("formula").GetProperty("population").GetDouble();
        double floor = model?.GetProperty("lowerFloor").GetDouble() ?? 0;
        var formula = new ThirdEvidence(cfg, settings, new LayerScreen.ThirdNames(training, cfg), prior);
        var excluded = cfg.GetProperty("unfindableKinds").Deserialize<string[]>()!.ToHashSet();
        var errors = cfg.GetProperty("oneNameErrorKinds").Deserialize<string[]>()!.ToHashSet();
        var screens = Variants.Select(_ => new Dictionary<string, Screen>()).ToArray();
        var outcomes = new Dictionary<string, Dictionary<string, ThirdExperiment.Counts>>();
        var changes = new Dictionary<string, Dictionary<string, GuardChanges>>();
        var anatomy = new Dictionary<string, Dictionary<string, Distribution>>();
        int caseCount = 0;
        foreach (var pop in populations)
        {
            var lookup = pop.Profiles.ToDictionary(p => p.ProfileKey);
            var date = pop.PublicationDate ?? new DateOnly(2026, 11, 26);
            LayerScreen.RunSecond(pop, cfg, (q, pairs, timing) =>
            {
                caseCount++;
                string[] groups = ["overall", q.Edge ? "rare" : "ordinary", "kind/" + q.Kind];
                var available = q.Own.Where(x => x.Value == true).Select(x => x.Key).ToHashSet();
                var findable = available.Where(k => !excluded.Contains(q.Kind) || SecondScreen.HasNameOrDocument(q, lookup[k], cfg)).ToHashSet();
                var rows = new List<Candidate>();
                var today = new List<(string Decision, int Truth)>();
                foreach (var p in pairs)
                {
                    bool own = q.Own.TryGetValue(p.Key, out var truth);
                    int t = own ? truth == true ? 0 : truth == false ? 1 : 2 : source == "world" ? 1 : 3;
                    if (p.Baselines != 0) today.Add((p.Today, t));
                    if (p.Levels.Length == 0) continue;
                    var start = Stopwatch.GetTimestamp();
                    var profile = lookup[p.Key];
                    var scored = formula.Read(q, profile, p, frequencies.Read(q.Subject, profile, p, null, symmetricFallback: true), t, own, date);
                    rows.Add(new(p, scored, findable.Contains(p.Key), p.EvaluationMs + Stopwatch.GetElapsedTime(start).TotalMilliseconds));
                }
                foreach (string group in groups)
                {
                    var c = Bucket(Bucket(outcomes, "today"), group);
                    c.Cases++;
                    c.AvailableSame += available.Count;
                    if (today.Count == 0) c.EmptyCases++;
                    else if (today.All(t => t.Decision == "NO_MATCH")) c.OnlyNoMatchCases++;
                    foreach (var (label, truth) in today) c.Add(truth, label, false, false, false);
                }
                if (!model.HasValue)
                {
                    var old = rows.Where(r => r.Route.Document || r.Route.Grade > 0).ToArray();
                    var decisions = ThirdExperiment.Decide(old.Select(c => c.Pair).ToArray(), .1, .01, "margin", 10, 7, false, true);
                    for (int i = 0; i < old.Length; i++)
                    {
                        if (decisions[i] != "REVIEW") continue;
                        var c = old[i];
                        void Bin(string axis, string value) => Bucket(Bucket(anatomy, axis), value).Add(c.Pair);
                        Bin("passMask", c.Route.Passes.ToString(CultureInfo.InvariantCulture));
                        Bin("grade", c.Route.Levels[0]);
                        Bin("posteriorDecile", Math.Min(9, (int)(c.Pair.Posterior * 10)).ToString(CultureInfo.InvariantCulture));
                        var profile = lookup[c.Route.Key];
                        string Presence(string level, bool both) => level == "missing" && both ? "both-uncompared" : level;
                        string[] fields = [
                            Presence(c.Pair.Birth.Length > 0 ? c.Pair.Birth : c.Route.Levels[1], q.Subject.DateOfBirth.HasValue && profile.DatesOfBirth.Count > 0),
                            Presence(c.Route.Levels[2], q.Subject.Gender.HasValue && profile.Gender.HasValue),
                            Presence(c.Route.Levels[3], q.Subject.Nationalities.Count > 0 && profile.Citizenship.Count > 0),
                            Presence(c.Pair.Document.Length > 0 ? c.Pair.Document : c.Route.Levels[4], q.Subject.Document != null && profile.Documents?.Count > 0),
                            Presence(c.Pair.Address, q.Subject.Addresses.Count > 0 && profile.AddressLines?.Count > 0)];
                        string[] fieldNames = ["birth", "gender", "nationality", "document", "address"];
                        for (int f = 0; f < fields.Length; f++) Bin(fieldNames[f], fields[f]);
                        Bin("fieldPattern", string.Join('/', fields));
                        Bin("factorPattern", string.Join('/', new[] { c.Route.Levels[0] }.Concat(fields).Append(c.Route.Levels[6]).Append(c.Pair.Work)));
                        Bin("lowerCut", c.Pair.Posterior >= .01 ? "at-or-above-.01" : c.Pair.Protect != 0 ? "protected" : "direct-or-competition-review");
                    }
                }

                var indexed = pairs.Where(p => available.Contains(p.Key)).ToDictionary(p => p.Key);
                int different = rows.Count(c => c.Pair.Truth == 1);
                for (int v = 0; v < Variants.Length; v++)
                {
                    var start = Stopwatch.GetTimestamp();
                    var kept = rows.Where(c => Keep(c, v)).ToArray();
                    var scored = kept.Select(c => c.Pair).ToArray();
                    var allowed = kept.Select(c => c.Route.Document || (c.Pair.Protect & 1) != 0 || c.Route.Strict == StrictGrade.SameName).ToArray();
                    double cost = timing[0] + timing[1] + timing[3] + kept.Sum(c => c.Cost) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var lost = new Dictionary<string, string>();
                    foreach (string key in findable.Except(kept.Where(c => c.Findable).Select(c => c.Pair.Key)))
                    {
                        indexed.TryGetValue(key, out var p);
                        lost[key] = p == null || p.Passes == 0 ? "not-retrieved/" + SecondScreen.ExplainMiss(q, lookup[key], cfg, date) :
                            p.Levels.Length == 0 ? "outside-L1-cap" : p.Strict == StrictGrade.TwoErrors ? "two-errors" :
                            p.Strict == StrictGrade.ShortTwoErrors ? "two-errors-short-name" :
                            p.DayFragment ? "day-fragment-rule-disabled" : p.CrossScript ? "no-accepted-reading-or-edit-across-aliases" :
                            p.Grade > 0 ? "fragment-or-multiple-edits-without-qualifying-day" : "no-qualifying-name-or-document";
                    }
                    int oldUnrelatedWrongNo = 0;
                    string[] guarded = [];
                    foreach (double upper in Uppers)
                        foreach (bool guard in Guards)
                        {
                            start = Stopwatch.GetTimestamp();
                            var decisions = ThirdExperiment.Decide(scored, upper, floor, "margin", 10, 7, false, true, guard ? allowed : null);
                            if (upper == .1 && guard)
                            {
                                cost += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                                oldUnrelatedWrongNo = kept.Where((r, i) => r.Route.Grade == 0 && r.Pair.Truth is 0 or 2 && decisions[i] == "NO_MATCH").Count();
                            }
                            if (guard) guarded = decisions;
                            else
                            {
                                foreach (string group in groups)
                                {
                                    var delta = Bucket(Bucket(changes, $"{Variants[v]}/{upper}"), group);
                                    for (int i = 0; i < scored.Length; i++) delta.Add(scored[i], guarded[i], decisions[i]);
                                }
                            }
                            string policy = $"{Variants[v]}/{upper}/{(guard ? "guard" : "free")}";
                            foreach (var group in groups) Tally(Bucket(Bucket(outcomes, policy), group), available.Count, scored, decisions);
                        }
                    foreach (var group in groups)
                    {
                        var b = Bucket(screens[v], group);
                        b.Cases++; b.Findable += findable.Count; b.AtL1 += rows.Count(c => c.Findable); b.Kept += kept.Count(c => c.Findable);
                        b.OldUnrelated += kept.Count(c => c.Route.Grade == 0);
                        b.OldUnrelatedSame += kept.Count(c => c.Route.Grade == 0 && c.Pair.Truth == 0);
                        b.OldUnrelatedWrongNo += oldUnrelatedWrongNo;
                        b.Candidates += kept.Length; b.Different += different; b.DifferentKept += kept.Count(c => c.Pair.Truth == 1);
                        foreach (string reason in lost.Values) b.Misses[reason] = b.Misses.GetValueOrDefault(reason) + 1;
                        b.Milliseconds += cost;
                    }
                }
            }, token, strict: true);
        }
        bool Gates(int i) => screens[i]["overall"].Recall >= .995 &&
            screens[i].Where(g => g.Key.StartsWith("kind/", StringComparison.Ordinal) && errors.Contains(g.Key[5..])).All(g => g.Value.Recall >= .98) &&
            screens[i]["overall"] is var s && s.Different > 0 && 1 - (double)s.DifferentKept / s.Different >= .8;
        int selected = model.HasValue ? Array.IndexOf(Variants, model.Value.GetProperty("selected").GetString()) :
            Enumerable.Range(0, Variants.Length).OrderByDescending(Gates).ThenByDescending(i => Gates(i) ? 1 : screens[i]["overall"].Recall)
                .ThenBy(i => outcomes[$"{Variants[i]}/0.1/guard"]["overall"].Reviews).First();
        if (selected < 0) throw new InvalidDataException("Unknown frozen name policy.");
        double selectedUpper = model.HasValue ? model.Value.GetProperty("selectedUpper").GetDouble() :
            Uppers.OrderBy(u => outcomes[$"{Variants[selected]}/{u}/guard"]["overall"].WrongMatch)
                .ThenBy(u => outcomes[$"{Variants[selected]}/{u}/guard"]["overall"].WrongNo)
                .ThenByDescending(u => outcomes[$"{Variants[selected]}/{u}/guard"]["overall"].TrueMatch).First();
        for (int i = 0; i < Variants.Length; i++)
            Console.WriteLine($"policy_ms_per_case\t{Variants[i]}\t{screens[i]["overall"].Milliseconds / caseCount:F6}");
        return new
        {
            experiment = "fourth",
            mode = model.HasValue ? "frozen" : "fit",
            source,
            density = source == "world" ? density : "official",
            seed,
            cases = caseCount,
            requestedProfiles = source == "world" ? profiles : (int?)null,
            actualProfiles = size,
            populationAudit,
            dependence,
            prior,
            parameterSha256 = digest,
            tableSha256 = tableHash,
            sources = populations.Select(p => new { p.SourceHash, p.PublicationDate }),
            selectedUpper,
            guardChanges = changes,
            lowerFloor = floor,
            selected = Variants[selected],
            selectedMeetsWorldGates = source == "world" ? Gates(selected) : (bool?)null,
            anatomy,
            screens = Variants.Select((variant, i) => new { variant, byKind = screens[i].ToDictionary(g => g.Key, g => g.Value.Report()) }),
            outcomes = outcomes.ToDictionary(p => p.Key, p => p.Value.ToDictionary(g => g.Key, g => Outcome(g.Value))),
            labelScope = source == "world" ? "constructed labels" : "designated targets only; no calibration"
        };
    }
}
