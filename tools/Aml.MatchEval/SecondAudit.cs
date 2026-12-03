using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal sealed record SecondRow(LayerObservation Features, string Kind, bool Edge, bool Labelled, string[] Groups, bool Indistinguishable = false, string? EdgeCheck = null);

internal sealed class SecondAudit
{
    private readonly List<int> exact = [], incidental = [], background = [];
    private readonly Dictionary<string, int> misses = [], rules = [];
    private readonly Dictionary<string, Errors> direct = [];
    internal readonly List<SecondRow> Residual = [];
    internal sealed class Errors
    {
        public int Ordinary { get; private set; }
        public int AmbiguousEdge { get; private set; }
        public int OtherEdge { get; private set; }
        public SortedDictionary<string, int> ByKind { get; } = new(StringComparer.Ordinal);
        internal void Add(string kind, bool edge, bool ambiguous)
        {
            ByKind[kind] = ByKind.GetValueOrDefault(kind) + 1;
            if (!edge) Ordinary++;
            else if (ambiguous) AmbiguousEdge++;
            else OtherEdge++;
        }
        internal Errors Copy()
        {
            var copy = new Errors { Ordinary = Ordinary, AmbiguousEdge = AmbiguousEdge, OtherEdge = OtherEdge };
            foreach (var (kind, n) in ByKind) copy.ByKind[kind] = n;
            return copy;
        }
    }

    internal void Density(FunnelQuery query, IReadOnlyList<LayerPair> pairs, HashSet<string> allTargets)
    {
        var hits = pairs.Where(p => p.ExactName).ToArray();
        exact.Add(hits.Length);
        incidental.Add(hits.Count(p => !query.Own.ContainsKey(p.Key)));
        background.Add(hits.Count(p => !allTargets.Contains(p.Key)));
    }
    internal void Miss(string kind, string why)
    {
        var key = kind + "/" + why;
        misses[key] = misses.GetValueOrDefault(key) + 1;
    }
    internal void Rule(FunnelQuery query, LayerPair pair, bool? truth, bool labelled, bool own, bool ambiguous, string[] groups)
    {
        void Count(string key) => rules[key] = rules.GetValueOrDefault(key) + 1;
        if (own && pair.PriorL3Rule.Length > 0)
        {
            string disposition = !labelled ? "unlabelled" : truth switch { true => "same", false => "different", _ => "undecidable" };
            Count(query.Kind + "/" + pair.PriorL3Rule + "/" + disposition + "/" + pair.Direct);
        }
        if (pair.Diverted.Length > 0 && own) Count(query.Kind + "/diverted/" + pair.Diverted);
        if (pair.Direct == "REVIEW" || !labelled || truth == (pair.Direct == "MATCH")) return;
        foreach (string g in groups)
        {
            if (!direct.TryGetValue(g, out var e)) direct[g] = e = new Errors();
            e.Add(query.Kind, query.Edge, ambiguous);
        }
    }
    // Only a designated target of an eligible edge construction can earn the exception.
    // Demand an agreeing name, full DOB, gender and nationality. Additional comparable fields must not differentiate the records.
    internal static bool Indistinguishable(FunnelQuery q, LayerPair pair, bool own, HashSet<string> eligible, out string? check)
    {
        check = null;
        if (!q.Edge || !eligible.Contains(q.Kind)) return false;
        if (!own) { check = "unrelated-list-profile"; return false; }
        if (pair.Levels.Length == 0) return false;
        if (pair.Levels.Any(level => level is "partial" or "conflict" or "unrelated")) check = "nonagreeing-level";
        else if (pair.Grade < 5 || !pair.ExactName || pair.Levels[1] != "agree" || pair.Levels[2] != "agree" || pair.Levels[3] != "agree")
            check = "shared-identifiers-incomplete";
        else check = "no-differentiating-field-established";
        return check == "no-differentiating-field-established";
    }
    private static object Distribution(List<int> counts)
    {
        var sorted = counts.Order().ToArray();
        return new
        {
            cases = sorted.Length,
            total = sorted.Sum(n => (long)n),
            mean = sorted.Average(),
            median = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2d,
            p95 = sorted[(int)Math.Ceiling(.95 * sorted.Length) - 1],
            max = sorted[^1],
            histogram = sorted.CountBy(v => v).ToDictionary()
        };
    }
    internal object Diagnostics(bool world) => new
    {
        exact = Distribution(exact),
        excludingOwn = Distribution(incidental),
        backgroundOnly = world ? Distribution(background) : null,
        samePairMisses = misses,
        designatedL3Audit = rules
    };
    internal Dictionary<string, object> Outcomes(LayerStages stages, SecondFormula formula, string name, SecondPolicy policy)
    {
        var entries = stages.GroupNames.ToDictionary(k => k, k =>
            (Matrix: stages.EndToEnd(k), Errors: direct.TryGetValue(k, out var errors) ? errors.Copy() : new Errors()));
        var edgeChecks = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in Residual)
        {
            string verdict = formula.Read(r.Features).Decide(name, policy);
            if (verdict == "REVIEW") continue;
            int t = LayerStages.Class(r.Features.Truth, r.Labelled), col = LayerStages.Column(verdict);
            if (r.EdgeCheck is { } check && r.Labelled && r.Features.Truth != (col == 0))
            {
                var key = r.Kind + "/" + check;
                edgeChecks[key] = edgeChecks.GetValueOrDefault(key) + 1;
            }
            foreach (string g in r.Groups)
            {
                var (matrix, errors) = entries[g];
                matrix[t][1]--; matrix[t][col]++;
                if (r.Labelled && r.Features.Truth != (col == 0)) errors.Add(r.Kind, r.Edge, r.Indistinguishable);
            }
        }
        foreach (var (key, count) in edgeChecks) Console.WriteLine($"edge_error_check\t{name}\t{key}\t{count}");
        return entries.ToDictionary(x => x.Key, x =>
        {
            var (matrix, e) = x.Value;
            return (object)new
            {
                funnel = Matrix(matrix, stages.Cases(x.Key)),
                errors = e,
                ordinaryGate = e.Ordinary == 0,
                edgeGate = e.OtherEdge == 0,
                today = Matrix(stages.Today(x.Key), stages.Cases(x.Key))
            };
        });
    }
    private static object Matrix(long[][] c, int cases)
    {
        long labelledMatch = c[0][0] + c[1][0] + c[2][0], wrong = c[1][0] + c[2][0], same = c[0].Sum();
        return new
        {
            same = c[0],
            different = c[1],
            undecidable = c[2],
            unlabelled = c[3],
            matchOfSameFound = FunnelSample.Ratio(c[0][0], same - c[0][3]),
            matchOfAllSame = FunnelSample.Ratio(c[0][0], same),
            wrongMatchAmongMatch = FunnelSample.Ratio(wrong, labelledMatch),
            wrongNoMatchAmongSame = FunnelSample.Ratio(c[0][2], same),
            wrongMatchUpper95 = labelledMatch == 0 ? (double?)null : FunnelCuts.ErrorUpper95(wrong, labelledMatch),
            wrongNoMatchUpper95 = same == 0 ? (double?)null : FunnelCuts.ErrorUpper95(c[0][2], same),
            reviewPerCase = FunnelSample.Ratio(c.Sum(r => r[1]), cases),
            decidedRate = FunnelSample.Ratio(c.Sum(r => r[0] + r[2]), c.Sum(r => r.Sum()))
        };
    }
}
