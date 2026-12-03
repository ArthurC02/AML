namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly double[] DistanceLimits = [.01, .1, .5, 1, 2, 5, 10, 100, 1000, double.PositiveInfinity];
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "090 and 091 return distinct anonymous report shapes.")]
    private static object BankTables(List<BankTrial> trials, Prediction[] predictions, double[][] priors, Prediction[]? independent = null, string[][][]? retained = null, (bool Lower, bool Upper)[][]? directions = null, bool audit = false, bool pooledCalibration = false)
    {
        Dictionary<string, Table> rows = [];
        Dictionary<string, int> causes = [], wrong = [], priorOnly = [], missing = [], ceiling = [], terms = [], intake = [];
        var labels = new List<(double Probability, bool Same, bool Lower, bool Upper, string List)>();
        Dictionary<string, int> touches = [], unresolved = [];
        var paired = new List<(double Grouped, double Independent, bool Same)>();
        bool sharp = independent != null;
        var arms = (from lower in LowerCuts.Prepend(0d)
                    from upper in BankUpper
                    select new Arm(lower + upper == 0 ? "today" : $"L{Key(lower)}-U{Key(upper)}", lower, upper)).ToArray();
        if (sharp) arms = [.. arms, new("calendar")];
        for (int t = 0; t < trials.Count; t++)
        {
            var trial = trials[t];
            var c = trial.Case;
            var candidates = c.Rows;
            var probabilities = predictions[t].Probabilities;
            Increment(intake, trial.List + "/" + candidates.Select(Truth).Max());
            var against = candidates.Select(Disagreements).ToArray();
            var present = candidates.Select(r => r.Fields.Any(f => f != "missing")).ToArray();
            var supporting = candidates.Select((r, i) => present[i] && Guard(r) && r.Fields.Any(f => f == "agree" || f.EndsWith("-agree", StringComparison.Ordinal))).ToArray();
            string Calendar(int i) => candidates[i].SinglePattern.GetValueOrDefault("calendar-11", candidates[i].Row.Route.Today);
            if (retained != null)
                for (int i = 0; i < candidates.Length; i++)
                {
                    var fields = retained[t][i];
                    against[i] = fields.Count(Difference) + (candidates[i].Row.Route.Strict is > StrictGrade.None and < StrictGrade.SameName ? 1 : 0);
                    if (directions != null && !directions[t][i].Lower) against[i] = 0;
                    supporting[i] = (directions == null || directions[t][i].Upper) && Guard(candidates[i]) && fields.Any(f => f == "agree" || f.EndsWith("-agree", StringComparison.Ordinal));
                }
            for (int i = 0; i < candidates.Length; i++)
            {
                var r = candidates[i];
                if ((sharp ? Calendar(i) : r.Row.Route.Today) == "REVIEW" && r.Row.Score.Truth < 2)
                {
                    if (independent != null) paired.Add((probabilities[i], independent[t].Probabilities[i], r.Row.Score.Truth == 0));
                    labels.Add((probabilities[i], r.Row.Score.Truth == 0, present[i] && against[i] >= 2, supporting[i], trial.List));
                }
                for (int j = 0; j < BankFields.Length; j++)
                    Increment(terms, BankFields[j] + "/" + r.Fields[j] + "/" + (r.Row.Score.Truth switch { 0 => "same", 1 => "different", _ => "unknown" }));
                Increment(terms, "name/" + r.Row.Route.Strict + "/" + (r.Row.Score.Truth switch { 0 => "same", 1 => "different", _ => "unknown" }));
            }
            foreach (var list in candidates.Select(r => r.Row.Source.List).Distinct().Append("overall"))
            {
                var indices = Enumerable.Range(0, candidates.Length).Where(i => list == "overall" || candidates[i].Row.Source.List == list).ToArray();
                var truth = indices.Select(i => Truth(candidates[i])).Max();
                if (sharp && indices.Select(i => Assess(candidates[i], candidates[i].Row.Route.Today)).Max() == Verdict.NoHit)
                    foreach (var pattern in new[] { "calendar-11", "merged" })
                        if (indices.Select(i => Assess(candidates[i], candidates[i].SinglePattern.GetValueOrDefault(pattern, candidates[i].Row.Route.Today))).Max() != Verdict.NoHit)
                            Increment(touches, list + "/" + pattern + "/" + truth);
                foreach (string group in new[] { "all", c.Rare ? "rare" : "ordinary" })
                {
                    string scope = group + "/" + list;
                    foreach (double upper in UpperCuts)
                    {
                        bool possible = truth == Verdict.NoHit && indices.All(i => candidates[i].Differs) ||
                            truth == Verdict.Hit && indices.Any(i => Truth(candidates[i]) == Verdict.Hit && ((candidates[i].Row.Score.Protect & 1) != 0 ||
                            candidates[i].Agrees && (1 - probabilities[i]) / probabilities[i] < upper));
                        if (possible) Increment(ceiling, scope + "/" + Key(upper));
                    }
                    foreach (var arm in arms)
                    {
                        string key = arm.Name + "/" + scope;
                        var table = Bucket(rows, key);
                        string Decision(int i, bool allowPrior)
                        {
                            var r = candidates[i];
                            string direct = sharp && arm.Name != "today" ? Calendar(i) : r.Row.Route.Today;
                            if (direct != "REVIEW") return direct;
                            double p = probabilities[i];
                            if (allowPrior && !present[i]) p = priors[t][i];
                            if (arm.Lower > 0 && p < arm.Lower && (present[i] && against[i] >= 2 || allowPrior && !present[i])) return "NO_MATCH";
                            if (arm.Upper > 0 && p >= arm.Upper && (supporting[i] || allowPrior && !present[i] && Guard(r))) return "MATCH";
                            return "REVIEW";
                        }
                        var decisions = indices.ToDictionary(i => i, i => Decision(i, false));
                        var outcome = indices.Select(i => Assess(candidates[i], decisions[i])).Max();
                        table.Cases++;
                        if (audit && Wrong(outcome, truth)) table.RecordError(outcome, indices.Select(i => (candidates[i].Row, Assess(candidates[i], decisions[i]), decisions[i])));
                        if (outcome == Verdict.Review)
                        {
                            table.Review++;
                            var open = indices.Where(i => Assess(candidates[i], decisions[i]) == Verdict.Review).ToArray();
                            table.Burdens.Add(open.Length);
                            if (open.All(i => decisions[i] == "MATCH")) table.SourceOnly++;
                            if (open.Any(i => !present[i] && decisions[i] == "REVIEW")) Increment(missing, key);
                            if (indices.Select(i => Assess(candidates[i], Decision(i, true))).Max() != outcome) Increment(priorOnly, key);
                            string cause = indices.All(i => decisions[i] != "REVIEW") ? "1-source-unknown" :
                                open.Length > 1 ? "2-multiple-open" : decisions[open[0]] == "MATCH" ? "7-other/source-unknown" : candidates[open[0]].Cause;
                            if (sharp && scope == "all/overall" && truth == Verdict.NoHit)
                            {
                                int lead = open.MaxBy(i => probabilities[i]);
                                double cut = arm.Lower > 0 ? arm.Lower : .01;
                                int bin = Array.FindIndex(DistanceLimits, limit => probabilities[lead] / cut < limit);
                                var observed = string.Join("+", BankFields.Select((f, i) => f + "=" + candidates[lead].Fields[i])
                                    .Where(f => !f.EndsWith("=missing", StringComparison.Ordinal)).Prepend("name=" + candidates[lead].Row.Route.Strict));
                                Increment(unresolved, arm.Name + "/" + bin + "/" + observed);
                            }
                            Increment(causes, key + "/" + truth + "/" + cause);
                        }
                        else if (truth == Verdict.Review) { if (outcome == Verdict.Hit) table.UnknownTruthHit++; else table.UnknownTruthNo++; }
                        else if (outcome == Verdict.NoHit) { if (truth == outcome) table.RightNo++; else table.WrongNo++; }
                        else if (outcome == truth) table.RightHit++; else table.WrongHit++;
                        if (group != "all" || outcome == Verdict.Review || truth == Verdict.Review || truth == outcome) continue;
                        string Evidence(int i)
                        {
                            var r = candidates[i];
                            if (r.Row.Route.Today == decisions[i]) return "product-" + decisions[i] + "-" + r.Codes + "-source-" + r.Row.Source.Read;
                            return decisions[i] + "-" + string.Join("+", BankFields.Select((name, j) => (name, v: r.Fields[j]))
                                .Where(f => f.v != "missing").Select(f => f.name + "=" + f.v).Prepend("name=" + r.Row.Route.Strict));
                        }
                        var failed = indices.Where(i => Assess(candidates[i], decisions[i]) == outcome && Truth(candidates[i]) != outcome);
                        Increment(wrong, key + "/" + outcome + "/" + c.Kind + "/" + string.Join("|", failed.Select(Evidence).Distinct().Order()));
                    }
                }
            }
        }
        var calibration = new Dictionary<string, object>();
        foreach (string list in trials.Select(t => t.List).Distinct().Append("overall"))
            foreach (var arm in arms.Where(a => a.Lower == 0 ^ a.Upper == 0))
            {
                bool lower = arm.Lower > 0;
                var bins = Enumerable.Range(1, BankEdges.Length - 1).Where(i => lower ? BankEdges[i] <= arm.Lower : BankEdges[i - 1] >= arm.Upper)
                    .Select(i =>
                    {
                        var pairs = labels.Where(l => (list == "overall" || l.List == list) && (lower ? l.Lower : l.Upper) && l.Probability >= BankEdges[i - 1] &&
                            (l.Probability < BankEdges[i] || BankEdges[i] == 1)).Select(l => (l.Probability, l.Same));
                        var b = Interval(pairs);
                        return new
                        {
                            from = BankEdges[i - 1],
                            to = BankEdges[i],
                            b.Count,
                            b.Same,
                            b.Predicted,
                            b.Observed,
                            b.Low,
                            b.High,
                            safe = b.Count > 0 && (lower ? b.Observed <= b.Predicted : b.Observed >= b.Predicted)
                        };
                    }).ToArray();
                calibration[arm.Name + "/" + list] = pooledCalibration
                    ? new { bins = bins.Select(b => new { b.from, b.to, b.Count, b.Same, b.Predicted, b.Observed, b.Low, b.High }) }
                    : new { bins, supported = bins.Any(b => b.Count > 0) && bins.Where(b => b.Count > 0).All(b => b.safe) };
            }
        var tables = new
        {
            intake,
            terms,
            calibration,
            causes,
            wrong,
            cases = rows.ToDictionary(p => p.Key, p => new
            {
                counts = p.Value.Report(audit),
                ceilingAtPointOne = ceiling.GetValueOrDefault(p.Key[(p.Key.IndexOf('/') + 1)..] + "/0.1"),
                ceilingAtPointZeroOne = ceiling.GetValueOrDefault(p.Key[(p.Key.IndexOf('/') + 1)..] + "/0.01"),
                missingEvidence = missing.GetValueOrDefault(p.Key),
                priorAloneWouldAnswer = priorOnly.GetValueOrDefault(p.Key)
            })
        };
        return !sharp ? tables : new
        {
            tables,
            touches,
            unresolved,
            grouped = Bins(paired.Select(p => (p.Grouped, p.Same)).ToArray()),
            independent = Bins(paired.Select(p => (p.Independent, p.Same)).ToArray())
        };

    }
}
