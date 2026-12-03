using Aml.Core.Identity;
using Aml.Core.Screening;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed class Table
    {
        public int Cases, RightHit, WrongHit, RightNo, WrongNo, Review, UnknownTruthHit, UnknownTruthNo, SourceOnly;
        public readonly List<int> Burdens = [];
        private int wrongHitSource, mixedWrongHit, wrongNoSanction;
        private readonly Dictionary<string, int> wrongNoReasons = [];
        private void RecordError(Verdict answer, Row[] rows)
        {
            if (answer == Verdict.Hit)
            {
                var contributing = rows.Where(x => x.Assessment == Verdict.Hit).Select(x => x.IdentityTruth).ToArray();
                if (contributing.Contains(0))
                {
                    wrongHitSource++;
                    if (contributing.Contains(1)) mixedWrongHit++;
                }
                return;
            }
            var missed = rows.Where(x => x.IdentityTruth == 0 && x.Source.Truth == ConditionStatus.Hit).ToArray();
            if (missed.Any(x => x.Source.List == "Sanction")) wrongNoSanction++;
            foreach (var code in missed.Select(x => x.Identity != IdentityDecision.NoMatch ? "source-reading" : x.Route.PreviousRule).Distinct())
                Increment(wrongNoReasons, code);
        }

        internal object Report()
        {
            Burdens.Sort();
            int? Quantile(double p) => Burdens.Count == 0 ? null : Burdens[(int)Math.Ceiling(p * Burdens.Count) - 1];
            double? Bound(int wrong, int correct) => wrong + correct == 0 ? null : ErrorUpper95(wrong, wrong + correct);
            return new
            {
                wrongNoHit = WrongNo,
                wrongNoUpper95 = Bound(WrongNo, RightNo),
                Cases,
                RightNo,
                RightHit,
                WrongHit,
                wrongHitUpper95 = Bound(WrongHit, RightHit),
                Review,
                UnknownTruthHit,
                UnknownTruthNo,
                SourceOnly,
                answeredShare = Cases == 0 ? (double?)null : (double)(Cases - Review) / Cases,
                reviewCandidatesMedian = Burdens.Count == 0 ? (double?)null : (Burdens[(Burdens.Count - 1) / 2] + Burdens[Burdens.Count / 2]) / 2d,
                reviewCandidatesP95 = Quantile(.95),
                wrongHitIdentity = WrongHit - wrongHitSource,
                wrongHitSource,
                mixedWrongHit,
                wrongNoSanction,
                wrongNoOther = WrongNo - wrongNoSanction,
                wrongNoReasons
            };
        }

        internal void Record(Row[] rows, Verdict assessment, Verdict truth)
        {
            Cases++;
            if (Wrong(assessment, truth)) RecordError(assessment, rows);
            switch (assessment)
            {
                case Verdict.Review:
                    Review++;
                    var pending = rows.Where(r => r.Assessment == Verdict.Review).ToArray();
                    Burdens.Add(pending.Length);
                    if (pending.All(r => r.Identity == IdentityDecision.Match && r.Source.Read == ConditionStatus.Unknown)) SourceOnly++;
                    break;
                case Verdict.NoHit when truth == Verdict.Review: UnknownTruthNo++; break;
                case Verdict.Hit when truth == Verdict.Review: UnknownTruthHit++; break;
                case Verdict.NoHit when truth == Verdict.NoHit: RightNo++; break;
                case Verdict.Hit when truth == Verdict.Hit: RightHit++; break;
                case Verdict.NoHit: WrongNo++; break;
                case Verdict.Hit: WrongHit++; break;
            }
        }
    }

    private static string Repair(Row[] rows, Verdict truth)
    {
        var identityRepaired = rows.Max(r => Result(r.Source.Read, r.IdentityTruth switch
        { 0 => IdentityDecision.Match, 1 => IdentityDecision.NoMatch, _ => IdentityDecision.Review }));
        var sourceRepaired = rows.Max(r => Result(r.Source.Truth, r.Identity));
        return (identityRepaired == truth, sourceRepaired == truth) switch
        { (true, false) => "identity", (false, true) => "source", (true, true) => "either-repair", _ => "joint-repair" };
    }
    // The one-sided exact limit solves P_p(X <= errors) = .05. At p >= errors/n
    // the terms decrease from errors toward zero; sum their ratios to avoid underflow.
    internal static double ErrorUpper95(long errors, long n)
    {
        if (errors == n) return 1;
        if (errors == 0) return -double.ExpM1(Math.Log(.05) / n);
        double logChoose = LogFactorial(n) - LogFactorial(errors) - LogFactorial(n - errors);
        double low = (double)errors / n, high = 1;
        for (int i = 0; i < 48; ++i)
        {
            double p = (low + high) / 2, odds = (1 - p) / p;
            double sum = 1, term = 1;
            for (long k = errors; k > 0; --k)
            {
                term *= k * odds / (n - k + 1);
                sum += term;
                if (term <= 1e-15 * sum) break;
            }
            double logCdf = logChoose + errors * Math.Log(p) + (n - errors) * double.LogP1(-p) + Math.Log(sum);
            if (logCdf > Math.Log(.05)) low = p;
            else high = p;
        }
        return high;
    }

    private static double LogFactorial(long n)
    {
        if (n < 32)
        {
            double sum = 0;
            for (int i = 2; i <= n; ++i) sum += Math.Log(i);
            return sum;
        }
        double x = n, inv = 1 / x;
        return (x + .5) * Math.Log(x) - x + .5 * Math.Log(2 * Math.PI)
            + inv * (1.0 / 12 - inv * inv * (1.0 / 360 - inv * inv / 1260));
    }

}
