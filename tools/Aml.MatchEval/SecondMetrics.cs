using System.Text.Json;

namespace Aml.MatchEval;

internal static class SecondMetrics
{
    private sealed class Cells
    {
        internal long Same, Different, Undecidable, Unlabelled;
        internal long Total => Same + Different + Undecidable + Unlabelled;
        internal void Add(SecondRow row)
        {
            if (!row.Labelled) Unlabelled++;
            else if (row.Features.Truth is true) Same++;
            else if (row.Features.Truth is false) Different++;
            else Undecidable++;
        }
        internal long Wrong(bool match) => (match ? Different : Same) + Undecidable;
        internal object Report(bool match) => new { concluded = Total, Same, Different, Undecidable, Unlabelled, wrong = Wrong(match) };
    }

    private sealed class Ledger(bool detail = false)
    {
        internal readonly Cells Match = new(), NoMatch = new();
        internal long Overlap, Disallowed;
        internal readonly SortedDictionary<string, long> WrongByKind = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, Cells> matchByKind = new(StringComparer.Ordinal), noMatchByKind = new(StringComparer.Ordinal);

        internal void Add(SecondRow row, bool match, bool reject, bool exempt)
        {
            if (match == reject)
            {
                if (match) Overlap++;
                return;
            }
            (match ? Match : NoMatch).Add(row);
            if (detail)
            {
                var byKind = match ? matchByKind : noMatchByKind;
                if (!byKind.TryGetValue(row.Kind, out var counter)) byKind.Add(row.Kind, counter = new());
                counter.Add(row);
            }
            if (row.Labelled && row.Features.Truth != match)
            {
                WrongByKind[row.Kind] = WrongByKind.GetValueOrDefault(row.Kind) + 1;
                if (!exempt) Disallowed++;
            }
        }

        internal object Report(long total, long same) => new
        {
            match = Match.Report(true),
            noMatch = NoMatch.Report(false),
            review = total - Match.Total - NoMatch.Total,
            bothTriggeredReview = Overlap,
            wrongByKind = WrongByKind,
            disallowedWrong = Disallowed,
            wrongMatchAmongMatchUpper95 = Match.Total == Match.Unlabelled ? (double?)null
                : FunnelCuts.ErrorUpper95(Match.Wrong(true), Match.Total - Match.Unlabelled),
            wrongNoMatchAmongSameUpper95 = same == 0 ? (double?)null : FunnelCuts.ErrorUpper95(NoMatch.Same, same)
        };

        internal Dictionary<string, object> ByKind(bool match) => (match ? matchByKind : noMatchByKind)
            .ToDictionary(p => p.Key, p => p.Value.Report(match), StringComparer.Ordinal);
    }

    private sealed class Calibration(int n)
    {
        private readonly long[] count = new long[n], positive = new long[n];
        private readonly double[] sum = new double[n];
        internal void Add(SecondRow row, double probability)
        {
            if (!row.Labelled || row.Features.Truth is not bool same) return;
            int i = Math.Min(n - 1, (int)(n * probability));
            count[i]++;
            if (same) positive[i]++;
            sum[i] += probability;
        }
        internal object Report()
        {
            var known = count.Sum();
            return new
            {
                known,
                ece = known == 0 ? (double?)null : sum.Select((x, i) => Math.Abs(x - positive[i])).Sum() / known,
                bins = count.Select((c, i) => new
                {
                    lower = (double)i / n,
                    upper = (double)(i + 1) / n,
                    count = c,
                    predicted = c == 0 ? (double?)null : sum[i] / c,
                    observed = c == 0 ? (double?)null : (double)positive[i] / c
                })
            };
        }
    }

    private sealed class Change
    {
        internal long Concluded, ToReview, Reversed;
        internal double Weight;
        internal void Add(string original, string masked, double bits)
        {
            Concluded++;
            Weight += bits;
            if (original == masked) return;
            if (masked == "REVIEW") ToReview++;
            else Reversed++;
        }
        internal object Report() => new
        {
            Concluded,
            meanWeightBits = Concluded == 0 ? (double?)null : Weight / Concluded,
            lost = ToReview + Reversed,
            ToReview,
            Reversed
        };
    }

    private static object Fields(string name, SecondPolicy policy, SecondFormula formula, IReadOnlyList<SecondRow> rows)
    {
        var changes = formula.Fields.Select(field => (field, match: new Change(), noMatch: new Change())).ToArray();
        Span<SecondFactor> factors = stackalloc SecondFactor[changes.Length];
        foreach (var row in rows)
        {
            formula.ReadFields(row.Features, factors);
            var original = formula.Combine(factors).Decide(name, policy);
            if (original == "REVIEW") continue;
            for (int i = 0; i < changes.Length; i++)
            {
                var masked = formula.Combine(factors, i).Decide(name, policy);
                (original == "MATCH" ? changes[i].match : changes[i].noMatch).Add(original, masked, factors[i].Weight(name));
            }
        }
        return changes.Select(c => new { c.field, match = c.match.Report(), noMatch = c.noMatch.Report() });
    }

    internal static void SelfCheck(JsonElement cfg)
    {
        var n = cfg.GetProperty("formula").GetProperty("population").GetDouble();
        var model = new SecondFormula(cfg, 0.1);
        var row = new LayerObservation(["missing", "agree", "conflict", "missing", "missing", "missing", "missing"],
            0, 0, 0, 0, true);
        var e = model.Read(row);
        static bool Close(double x, double y) => Math.Abs(x - y) <= Math.Max(1, Math.Abs(y)) * 1e-10;
        // Exact day and gender disagreement: u_day=1/(365.25*60), m_gender=.01.
        double expected = n / (365.25 * 60 * .01);
        double lr = (4250.0 / 5050) * 365.25 * 60 * (.01 / .5);
        if (!Close(e.E, expected) || !Close(e.EquivalentB, n / lr) || e.Disagreement != .01 ||
            !Close(e.PosteriorD, .1 / (.1 + .9 * expected / n)) || !Close(e.PosteriorB, .1 * lr / (.1 * lr + .9)) ||
            e != model.Read(row with { Truth = false }) || e.Decide("D", new(e.E, .01)) != "REVIEW" ||
            e.Decide("D", new(e.E * 2, 1)) != "REVIEW" || e.Decide("D", new(null, 1)) != "NO_MATCH")
            throw new InvalidDataException("Second experiment field factors, posterior or trigger boundaries differ.");
        var missing = row with { Levels = Enumerable.Repeat("missing", 7).ToArray() };
        var positive = row with { Levels = ["exact", "agree", "agree", "agree", "agree", "missing", "missing"], NameFrequency = .001 };
        SecondRow[] pairs = [new(positive, "positive", false, true, []), new(row with { Truth = false }, "negative", false, true, []),
            new(missing with { Truth = null }, "unknown", false, false, [])];
        var fit = Run(pairs, cfg, .1, null);
        if (model.Read(positive).Decide("D", fit.Cuts.D) != "MATCH" || e.Decide("D", fit.Cuts.D) != "NO_MATCH" ||
            model.Read(missing).Decide("D", fit.Cuts.D) != "REVIEW" ||
            Run(pairs, cfg, .1, JsonSerializer.SerializeToElement(fit.Cuts)).Cuts != fit.Cuts)
            throw new InvalidDataException("Second experiment policy selection or frozen transfer differs.");
    }

    internal static (object Report, SecondCuts Cuts) Run(IReadOnlyList<SecondRow> residual, JsonElement cfg, double prior, JsonElement? frozen)
    {
        if (!double.IsFinite(prior) || prior <= 0 || prior >= 1) throw new ArgumentOutOfRangeException(nameof(prior));
        var settings = cfg.GetProperty("second");
        var upper = settings.GetProperty("upperE").Deserialize<double[]>()!;
        var lower = settings.GetProperty("disagreementFloors").Deserialize<double[]>()!;
        var diagnostic = settings.GetProperty("fieldDiagnostic").Deserialize<SecondPolicy>(JsonSerializerOptions.Web)!;
        var ambiguous = settings.GetProperty("ambiguousKinds").Deserialize<string[]>()!.ToHashSet(StringComparer.Ordinal);
        var formula = new SecondFormula(cfg, prior);
        var evidence = residual.Select(r => formula.Read(r.Features)).ToArray();
        var same = residual.Count(r => r.Labelled && r.Features.Truth is true);
        var frozenCuts = frozen?.Deserialize<SecondCuts>(JsonSerializerOptions.Web);
        var results = new Dictionary<string, object>();
        var selected = new Dictionary<string, SecondPolicy>();
        foreach (var name in new[] { "D", "B" })
        {
            var calibration = new Calibration(settings.GetProperty("calibrationBins").GetInt32());
            var h = upper.Select(_ => new Ledger(true)).ToArray();
            var l = lower.Select(_ => new Ledger(true)).ToArray();
            var grid = (from x in upper.Cast<double?>().Append(null)
                        from y in lower.Cast<double?>().Append(null)
                        select (policy: new SecondPolicy(x, y), counts: new Ledger())).ToArray();
            for (int i = 0; i < residual.Count; i++)
            {
                var r = residual[i];
                var e = evidence[i];
                bool exempt = r.Edge && r.Indistinguishable && ambiguous.Contains(r.Kind);
                calibration.Add(r, name == "D" ? e.PosteriorD : e.PosteriorB);
                for (int j = 0; j < h.Length; j++) h[j].Add(r, e.Matches(name, upper[j]), false, exempt);
                for (int j = 0; j < l.Length; j++) l[j].Add(r, false, e.Rejects(lower[j]), exempt);
                foreach (var g in grid) g.counts.Add(r, e.Matches(name, g.policy.MaxE), e.Rejects(g.policy.DisagreementFloor), exempt);
            }
            var policy = frozenCuts is null ? grid.Where(p => p.counts.Disallowed == 0)
                .OrderByDescending(p => p.counts.Match.Total + p.counts.NoMatch.Total)
                .ThenBy(p => p.counts.Match.Wrong(true) + p.counts.NoMatch.Wrong(false))
                .ThenBy(p => p.policy.MaxE ?? 0).ThenBy(p => p.policy.DisagreementFloor ?? 0).First().policy
                : name == "D" ? frozenCuts.D : frozenCuts.B;
            var chosen = grid.Single(g => g.policy == policy).counts;
            selected.Add(name, policy);
            results.Add(name, new
            {
                upper = upper.Select((cut, i) => new { cut, totals = h[i].Match.Report(true), byKind = h[i].ByKind(true) }),
                lower = lower.Select((cut, i) => new { cut, totals = l[i].NoMatch.Report(false), byKind = l[i].ByKind(false) }),
                grid = grid.Select(g => new { g.policy, totals = g.counts.Report(residual.Count, same) }),
                chosen = chosen.Report(residual.Count, same),
                calibration = calibration.Report(),
                fields = Fields(name, policy, formula, residual),
                fieldDiagnostic = new
                {
                    policy = diagnostic,
                    totals = grid.Single(g => g.policy == diagnostic).counts.Report(residual.Count, same),
                    fields = Fields(name, diagnostic, formula, residual)
                }
            });
        }
        return (new { l4Residual = residual.Count, prior, formulas = results }, new(selected["D"], selected["B"]));
    }
}
