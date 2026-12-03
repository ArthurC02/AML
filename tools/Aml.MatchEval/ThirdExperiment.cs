using System.Text.Json;

namespace Aml.MatchEval;

internal static class ThirdExperiment
{
    internal static JsonElement Configure(JsonElement cfg, JsonElement extra)
    {
        var adjusted = System.Text.Json.Nodes.JsonNode.Parse(cfg.GetRawText())!.AsObject();
        foreach (var key in new[] { "residences", "surnameShapeGroups", "keyboardRows", "homophoneGroups" })
            adjusted[key] = System.Text.Json.Nodes.JsonNode.Parse(extra.GetProperty(key).GetRawText());
        return JsonSerializer.SerializeToElement(adjusted);
    }

    private sealed record Case(string Kind, bool Edge, int AvailableSame, ThirdPair[] Pairs, (string Decision, int Truth)[] Today);
    internal sealed class Counts
    {
        internal long AvailableSame, Cases, Found, TrueMatch, Matches, NoMatches, Reviews, Dropped, Lost, WrongMatch, WrongNo, LabelledMatch, LabelledNo;
        internal long EmptyCases, OnlyNoMatchCases, WrongNameLost, NonExactLost, FaintOnlyLost;
        internal void Add(int truth, string result, bool changed, bool errorKind, bool faintOnly)
        {
            if (truth == 0) Found++;
            switch (result)
            {
                case "MATCH":
                    Matches++;
                    if (truth != 3) LabelledMatch++;
                    if (truth == 0) TrueMatch++;
                    else if (truth != 3) WrongMatch++;
                    break;
                case "NO_MATCH":
                    NoMatches++;
                    if (truth != 3) LabelledNo++;
                    if (truth is 0 or 2) WrongNo++;
                    break;
                case "DROP": Dropped++; break;
                default: Reviews++; break;
            }
            if (truth == 0 && result is "NO_MATCH" or "DROP")
            {
                Lost++;
                if (changed) NonExactLost++;
                if (errorKind) WrongNameLost++;
                if (faintOnly) FaintOnlyLost++;
            }
        }

        internal object Report() => new
        {
            Cases,
            Found,
            AvailableSame,
            trueMatchAmongAvailable = FunnelSample.Ratio(TrueMatch, AvailableSame),
            TrueMatch,
            sameMatchShare = FunnelSample.Ratio(TrueMatch, Found),
            Matches,
            NoMatches,
            concluded = Matches + NoMatches,
            Reviews,
            reviewsPerCase = FunnelSample.Ratio(Reviews, Cases),
            WrongMatch,
            WrongNo,
            LabelledMatch,
            LabelledNo,
            Lost,
            WrongNameLost,
            NonExactLost,
            FaintOnlyLost,
            Dropped,
            EmptyCases,
            OnlyNoMatchCases,
            lostSameAmongFoundUpper95 = Upper(Lost, Found),
            wrongMatchUpper95 = Upper(WrongMatch, LabelledMatch),
            wrongNoMatchUpper95 = Upper(WrongNo, LabelledNo)
        };
        private static double? Upper(long k, long n) => n == 0 ? null : FunnelCuts.ErrorUpper95(k, n);
    }

    internal static string[] Decide(ThirdPair[] rows, double upper, double floor, string competition, double margin,
        int protections, bool drop, bool weighted, bool[]? allowScoreMatch = null)
    {
        var decisions = new string[rows.Length];
        var contenders = new List<(int Index, double E, bool Direct)>();
        for (int i = 0; i < rows.Length; i++)
        {
            var p = rows[i];
            double e = weighted ? p.E : p.OriginalNameE;
            bool match = e < upper, reject = p.Posterior < floor && (p.Protect & protections) == 0;
            decisions[i] = p.Merged ? "REVIEW" : drop && reject && !match ? "DROP" : p.Direct != "REVIEW" ? p.Direct :
                match == reject ? "REVIEW" : match ? "MATCH" : "NO_MATCH";
            if (decisions[i] == "MATCH" && p.Direct == "REVIEW" && allowScoreMatch != null && !allowScoreMatch[i]) decisions[i] = "REVIEW";
            if (decisions[i] == "MATCH") contenders.Add((i, e, p.DocumentMatch));
        }
        if (contenders.Count > 1 && competition != "all")
        {
            var ordered = contenders.OrderByDescending(x => x.Direct).ThenBy(x => x.E).ThenBy(x => rows[x.Index].Key, StringComparer.Ordinal).ToArray();
            bool clear = competition == "strongest" || ordered[0].Direct && !ordered[1].Direct ||
                ordered[1].E > ordered[0].E * margin;
            foreach (var x in ordered.Skip(clear ? 1 : 0)) decisions[x.Index] = "REVIEW";
        }
        return decisions;
    }

    internal static void SelfCheck()
    {
        var faint = new ThirdPair("a", 0, true, false, "NO_MATCH", 1, 1, 1, 1e-7, 0, 0, true, false, false, "", "");
        if (Decide([faint], .1, .01, "all", 1, 7, true, true)[0] != "DROP")
            throw new InvalidDataException("The L2 drop must precede a direct rejection.");
        var possible = faint with { Direct = "REVIEW" };
        foreach (var bit in new[] { 1, 2, 4 })
            if (Decide([possible with { Protect = bit }], .1, .01, "all", 1, 7, false, true)[0] != "REVIEW")
                throw new InvalidDataException("Lower-cut protection failed.");
        var strongest = possible with { E = .001, Posterior = .9 };
        var runnerUp = strongest with { Key = "b", E = .005 };
        if (!Decide([strongest, runnerUp], .1, .01, "margin", 10, 7, false, true).SequenceEqual(["REVIEW", "REVIEW"]) ||
            !Decide([strongest, runnerUp], .1, .01, "margin", 2, 7, false, true).SequenceEqual(["MATCH", "REVIEW"]))
            throw new InvalidDataException("Case competition failed.");
    }

    internal static object Run(IReadOnlyList<FunnelPopulation> populations, FunnelPopulation training, Layers.Frequencies frequencies,
        JsonElement cfg, JsonElement settings, JsonElement? model, string source, string density, int seed, int profiles,
        double dependence, string digest, string? tableHash, object? populationAudit, CancellationToken token)
    {
        var names = new LayerScreen.ThirdNames(training, cfg);
        var size = populations.Select(p => p.Profiles.Count).Distinct().Single();
        var prior = size / cfg.GetProperty("formula").GetProperty("population").GetDouble();
        var formula = new ThirdEvidence(cfg, settings, names, prior);
        var cases = new List<Case>();
        var errors = cfg.GetProperty("oneNameErrorKinds").Deserialize<string[]>()!.ToHashSet();
        foreach (var pop in populations)
        {
            var lookup = pop.Profiles.ToDictionary(p => p.ProfileKey);
            SecondScreen.Run(pop, cfg, (q, pairs, _) =>
            {
                var rows = new List<ThirdPair>();
                var today = new List<(string, int)>();
                foreach (var p in pairs)
                {
                    bool own = q.Own.TryGetValue(p.Key, out var truth);
                    int t = own ? truth == true ? 0 : truth == false ? 1 : 2 : source == "world" ? 1 : 3;
                    if (p.Baselines != 0) today.Add((p.Today, t));
                    if (p.Levels.Length == 0) continue;
                    var profile = lookup[p.Key];
                    rows.Add(formula.Read(q, profile, p, frequencies.Read(q.Subject, profile, p, null, symmetricFallback: true), t, own, pop.PublicationDate ?? new DateOnly(2026, 11, 26)));
                }
                cases.Add(new(q.Kind, q.Edge, q.Own.Values.Count(t => t == true), [.. rows], [.. today]));
            }, token);
        }
        var floors = settings.GetProperty("floors").Deserialize<double[]>()!.Append(0d).Distinct().ToArray();
        var uppers = settings.GetProperty("upper").Deserialize<double[]>()!;
        var margins = settings.GetProperty("marginRatios").Deserialize<double[]>()!;
        Dictionary<string, Counts> Measure(double upper, double floor, string competition = "margin", double margin = 10,
            int protections = 7, bool drop = false, bool weighted = true, bool baseline = false, bool designatedOnly = false)
        {
            var groups = new Dictionary<string, Counts>(StringComparer.Ordinal);
            foreach (var c in cases)
            {
                var labels = baseline ? c.Today.Select(x => x.Decision).ToArray() : Decide(c.Pairs, upper, floor, competition, margin, protections, drop, weighted);
                bool empty = labels.All(x => x == "DROP"), onlyNo = !empty && labels.All(x => x is "NO_MATCH" or "DROP");
                foreach (string group in new[] { "overall", c.Edge ? "rare" : "ordinary", c.Kind }.Distinct())
                {
                    if (!groups.TryGetValue(group, out var n)) groups[group] = n = new();
                    n.Cases++;
                    n.AvailableSame += c.AvailableSame;
                    if (empty) n.EmptyCases++;
                    if (onlyNo) n.OnlyNoMatchCases++;
                    for (int i = 0; i < labels.Length; i++)
                        if (!designatedOnly || c.Pairs[i].Own) n.Add(baseline ? c.Today[i].Truth : c.Pairs[i].Truth, labels[i], !baseline && c.Pairs[i].ChangedName, errors.Contains(c.Kind), !baseline && c.Pairs[i].FaintOnly);
                }
            }
            return groups;
        }
        static object Detail(Dictionary<string, Counts> g) => g.ToDictionary(x => x.Key, x => x.Value.Report());
        var baseline = Measure(0, 0, baseline: true);
        var selected = new List<double>();
        var comparisons = new List<object>();
        var same = cases.SelectMany(c => c.Pairs).Where(p => p.Truth == 0).ToArray();
        for (int index = 0; index < uppers.Length; index++)
        {
            double upper = uppers[index];
            var curves = floors.Select(floor => (floor, groups: Measure(upper, floor))).ToArray();
            double chosen = model?.GetProperty("selectedFloors")[index].GetDouble() ?? 0;
            selected.Add(chosen);
            comparisons.Add(new
            {
                upper,
                chosen,
                meetsReviewTarget = curves.Single(c => c.floor == chosen).groups["overall"].Reviews <= baseline["overall"].Reviews,
                curve = curves.Select(c => new
                {
                    c.floor,
                    byKind = Detail(c.groups),
                    dropAtL2 = Detail(Measure(upper, c.floor, drop: true)),
                    protection = Enumerable.Range(0, 5).Select(i =>
                    {
                        int mask = i switch { 0 => 0, 1 => 1, 2 => 2, 3 => 4, _ => 7 };
                        var counts = Measure(upper, c.floor, protections: mask)["overall"];
                        return new { mask, counts.WrongNo, counts.Lost };
                    }).ToArray()
                }).ToArray(),
                nearNameBefore = Detail(Measure(upper, 0, weighted: false)),
                nearNameAfter = Detail(Measure(upper, 0)),
                variants = new[] { ("all", 0d), ("strongest", 0d) }.Concat(margins.Select(m => ("margin", m))).Select(v =>
                    new { rule = v.Item1, margin = v.Item2, byKind = Detail(Measure(upper, chosen, v.Item1, v.Item2)), designated = Detail(Measure(upper, chosen, v.Item1, v.Item2, designatedOnly: true)) }).ToArray(),
                ceiling = new
                {
                    same = same.Length,
                    observedUnder = same.Count(p => p.E < upper),
                    attainableUnder = same.Count(p => p.BestE < upper),
                    aboveByMissingMask = same.Where(p => p.BestE >= upper).CountBy(p => p.Missing).ToDictionary()
                }
            });
        }
        object? Calibration()
        {
            if (source != "world") return null;
            var rows = cases.SelectMany(c => c.Pairs).Where(p => p.Truth is 0 or 1).ToArray();
            var grouped = rows.ToLookup(p => Math.Min(9, (int)(10 * p.Posterior)));
            var bins = Enumerable.Range(0, 10).Select(i => new
            {
                bin = i,
                count = grouped[i].Count(),
                same = grouped[i].Count(p => p.Truth == 0),
                expected = grouped[i].Sum(p => p.Posterior)
            }).ToArray();
            return new
            {
                scored = rows.Length,
                undecidable = cases.Sum(c => c.Pairs.Count(p => p.Truth == 2)),
                ece = rows.Length == 0 ? (double?)null : bins.Sum(b => Math.Abs(b.expected - b.same)) / rows.Length,
                bins
            };
        }
        return new
        {
            experiment = "third",
            mode = model.HasValue ? "frozen" : "fit",
            source,
            density = source == "world" ? density : "official",
            seed,
            cases = cases.Count,
            requestedProfiles = source == "world" ? profiles : (int?)null,
            actualProfiles = size,
            populationAudit,
            prior,
            dependence,
            parameterSha256 = digest,
            tableSha256 = tableHash,
            referenceNameDraws = names.Size,
            sources = populations.Select(p => new { p.SourceHash, p.PublicationDate }),
            observedPatterns = cases.SelectMany(c => c.Pairs).SelectMany(p => new[] { p.Birth, p.Document }).Where(x => x.Length > 0).CountBy(x => x).ToDictionary(),
            calibration = Calibration(),
            labelScope = source == "world" ? "all constructed pairs; undecidable separated" : "designated targets only; no calibration",
            designatedFields = cases.GroupBy(c => c.Kind).ToDictionary(g => g.Key, g =>
            {
                var pairs = g.SelectMany(c => c.Pairs).Where(p => p.Own).ToArray();
                return new { pairs = pairs.Length, address = pairs.CountBy(p => p.Address).ToDictionary(), work = pairs.CountBy(p => p.Work).ToDictionary() };
            }),
            baseline = Detail(baseline),
            selectedFloors = selected,
            comparisons
        };
    }
}
