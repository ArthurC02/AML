using Aml.Core.Identity;
using Aml.Core.Screening;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed record Arm(string Name, double Lower = 0, double Upper = 0);
    private sealed class ArmCounts
    {
        internal readonly Table Table = new();
        internal string Scope = "";
        public int NewlyRightNo { get; set; }
        public int NewlyWrongNo { get; set; }
        public int NewlyUnknownNo { get; set; }
        public int CandidateMatch { get; set; }
        public int CandidateReject { get; set; }
    }

    private static Verdict Truth(Candidate c) => c.Row.Score.Truth == 1 || c.Row.Source.Truth == ConditionStatus.NotHit ? Verdict.NoHit :
        c.Row.Score.Truth == 0 && c.Row.Source.Truth == ConditionStatus.Hit ? Verdict.Hit : Verdict.Review;
    private static Verdict Assess(Candidate c, string label) => Result(c.Row.Source.Read, label switch
    { "MATCH" => IdentityDecision.Match, "NO_MATCH" => IdentityDecision.NoMatch, _ => IdentityDecision.Review });
    private static void Increment(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static object AssessArms(Prediction[] predictions, Dictionary<string, Reliability> tails, Reliability[] bins,
        Dictionary<string, Reliability> localTails, bool calibrated, bool world, Reliability[] localBins, bool audit)
    {
        List<Arm> arms = [new("today"), new("narrow")];
        foreach (double lo in LowerCuts.Prepend(0d))
            foreach (double hi in UpperCuts.Prepend(0d))
                if (hi + lo > 0) arms.Add(new($"narrow/L{Key(lo)}/U{Key(hi)}", lo, hi));
        Dictionary<string, ArmCounts> counts = [];
        Dictionary<string, int> patternPairs = [], causes = [], ceiling = [], wrong = [], patterns = [], newlyAnsweredKinds = [];
        foreach (var p in PatternNames)
            foreach (string t in new[] { "NoHit", "Hit", "Review" }) patterns[p + "/" + t] = 0;
        foreach (var prediction in predictions)
        {
            var c = prediction.Case;
            var rows = c.Rows;
            foreach (var row in rows)
                foreach (var pattern in row.PresentPatterns) Increment(patternPairs, pattern + "/" + row.Row.Route.Today);
            var labels = new Dictionary<string, string[]>();
            foreach (var arm in arms)
            {
                bool reject = arm.Lower > 0 && tails["lower/" + Key(arm.Lower)].Supported;
                bool match = arm.Upper > 0 && tails["upper/" + Key(arm.Upper)].Supported;
                labels[arm.Name] = rows.Select((r, i) =>
                {
                    if (arm.Name == "today") return r.Row.Route.Today;
                    if (r.Narrow != "REVIEW") return r.Narrow;
                    double prob = prediction.Probabilities[i];
                    if (!bins[Math.Min(9, (int)(prob * 10))].Supported) return "REVIEW";
                    if (reject && prob < arm.Lower) return "NO_MATCH";
                    if (match && Guard(r) && (1 - prob) / prob < arm.Upper) return "MATCH";
                    return "REVIEW";
                }).ToArray();
            }

            foreach (var list in rows.Select(r => r.Row.Source.List).Distinct().Append("overall"))
            {
                var which = Enumerable.Range(0, rows.Length).Where(i => list == "overall" || rows[i].Row.Source.List == list).ToArray();
                var truth = which.Select(i => Truth(rows[i])).DefaultIfEmpty().Max();
                Verdict Fold(string[] ids) => which.Select(i => Assess(rows[i], ids[i])).DefaultIfEmpty().Max();
                var today = Fold(labels["today"]);
                var narrow = Fold(labels["narrow"]);
                if (list == "overall" && today == Verdict.NoHit)
                {
                    foreach (var pattern in which.SelectMany(i => rows[i].SinglePattern.Keys).Distinct())
                    {
                        var one = rows.Select(r => r.SinglePattern.GetValueOrDefault(pattern, r.Row.Route.Today)).ToArray();
                        if (Fold(one) != today) Increment(patterns, pattern + "/" + truth);
                    }
                }
                foreach (string group in new[] { "all", c.Rare ? "rare" : "ordinary" })
                {
                    string scope = group + "/" + list;
                    foreach (var upper in UpperCuts)
                    {
                        string key = scope + "/" + Key(upper);
                        bool possible = truth == Verdict.NoHit && which.Length > 0 && which.All(i => rows[i].Differs) ||
                            truth == Verdict.Hit && which.Any(i => Truth(rows[i]) == Verdict.Hit && ((rows[i].Row.Score.Protect & 1) != 0 ||
                                rows[i].Agrees && Guard(rows[i]) && (1 - prediction.Probabilities[i]) / prediction.Probabilities[i] < upper));
                        ceiling.TryAdd(key, 0);
                        if (possible) Increment(ceiling, key);
                    }
                    if (today == Verdict.Review)
                    {
                        var open = which.Where(i => Assess(rows[i], labels["today"][i]) == Verdict.Review).ToArray();
                        string cause = which.All(i => labels["today"][i] != "REVIEW") ? "1-source-unknown" :
                            open.Length > 1 ? "2-multiple-open" : labels["today"][open[0]] == "MATCH" ? "7-other/source-unknown/" + rows[open[0]].Codes : rows[open[0]].Cause;
                        Increment(causes, scope + "/" + truth + "/" + cause);
                    }
                    foreach (var arm in arms)
                    {
                        var ids = labels[arm.Name];
                        var key = arm.Name + "/" + scope;
                        var bucket = Bucket(counts, key);
                        bucket.Scope = scope;
                        var t = bucket.Table;
                        var outcome = Fold(ids);
                        t.Cases++;
                        if (audit && Wrong(outcome, truth)) t.RecordError(outcome, which.Select(i => (rows[i].Row, Assess(rows[i], ids[i]), ids[i])));
                        if (outcome == Verdict.Review)
                        {
                            t.Review++;
                            var open = which.Where(i => Assess(rows[i], ids[i]) == Verdict.Review).ToArray();
                            t.Burdens.Add(open.Length);
                            if (open.All(i => ids[i] == "MATCH" && rows[i].Row.Source.Read == ConditionStatus.Unknown)) t.SourceOnly++;
                        }
                        else if (truth == Verdict.Review) { if (outcome == Verdict.Hit) t.UnknownTruthHit++; else t.UnknownTruthNo++; }
                        else if (outcome == Verdict.Hit) { if (truth == outcome) t.RightHit++; else t.WrongHit++; }
                        else if (truth == outcome) t.RightNo++; else t.WrongNo++;
                        if (arm.Lower + arm.Upper > 0)
                        {
                            bucket.CandidateMatch += which.Count(i => rows[i].Narrow == "REVIEW" && ids[i] == "MATCH");
                            bucket.CandidateReject += which.Count(i => rows[i].Narrow == "REVIEW" && ids[i] == "NO_MATCH");
                            if (narrow == Verdict.Review && outcome == Verdict.NoHit)
                            {
                                if (truth == Verdict.NoHit) bucket.NewlyRightNo++;
                                else if (truth == Verdict.Hit) bucket.NewlyWrongNo++;
                                else bucket.NewlyUnknownNo++;
                                if (group == "all") Increment(newlyAnsweredKinds, arm.Name + "/" + list + "/" + c.Kind + "/" + truth);
                            }
                        }
                        if (group != "all" || outcome == truth || outcome == Verdict.Review || truth == Verdict.Review) continue;
                        Verdict Correct(bool identity)
                        {
                            return which.Select(i =>
                            {
                                var r = rows[i];
                                string id = identity ? r.Row.Score.Truth switch { 0 => "MATCH", 1 => "NO_MATCH", _ => "REVIEW" } : ids[i];
                                return Result(identity ? r.Row.Source.Read : r.Row.Source.Truth,
                                    id switch { "MATCH" => IdentityDecision.Match, "NO_MATCH" => IdentityDecision.NoMatch, _ => IdentityDecision.Review });
                            }).DefaultIfEmpty().Max();
                        }
                        string why = (Correct(true) == truth, Correct(false) == truth) switch
                        { (true, false) => "identity", (false, true) => "source", (true, true) => "either-repair", _ => "joint-repair" };
                        Increment(wrong, arm.Name + "/" + list + "/" + outcome + "/" + why + "/" + c.Kind);
                    }
                }
            }
        }
        int Answered(string arm) => counts[arm + "/all/overall"].Table.Cases - counts[arm + "/all/overall"].Table.Review;
        int? Sanction(string arm) => counts.GetValueOrDefault(arm + "/all/Sanction")?.Table.WrongNo;
        int Ordinary(string arm) => counts.GetValueOrDefault(arm + "/ordinary/overall")?.Table.WrongHit ?? 0;
        bool Supported(string tail) => tails[tail].Supported && localTails[tail].Supported;
        var checks = arms.ToDictionary(a => a.Name, a => new
        {
            moreAnswered = Answered(a.Name) > Answered("today"),
            sanctionWrongNoChange = Sanction(a.Name) - Sanction("today"),
            ordinaryWrongHitChange = Ordinary(a.Name) - Ordinary("today"),
            cutsSupportedOnWorld = world && (a.Lower == 0 || Supported("lower/" + Key(a.Lower)) && bins[0].Supported && localBins[0].Supported) &&
                (a.Upper == 0 || Supported("upper/" + Key(a.Upper)) && bins[9].Supported && localBins[9].Supported),
            calibrationEstablished = calibrated
        });
        return new
        {
            checks,
            causes,
            patternPairs,
            ceiling,
            patterns,
            wrong,
            newlyAnsweredKinds,
            arms = counts.ToDictionary(k => k.Key, k => new
            {
                cases = k.Value.Table.Report(audit),
                ceilingAtPointOne = ceiling[k.Value.Scope + "/0.1"],
                ceilingAtPointZeroOne = ceiling[k.Value.Scope + "/0.01"],
                k.Value.NewlyRightNo,
                k.Value.NewlyWrongNo,
                k.Value.NewlyUnknownNo,
                k.Value.CandidateMatch,
                k.Value.CandidateReject
            })
        };
    }
}
