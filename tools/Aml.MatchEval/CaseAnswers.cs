using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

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
            foreach (var code in missed.Select(x => x.Identity != IdentityDecision.NoMatch ? "source-reading" : x.Route.Identity.ReasonCodes[0]).Distinct())
                Increment(wrongNoReasons, code);
        }

        internal object Report()
        {
            Burdens.Sort();
            int? Quantile(double p) => Burdens.Count == 0 ? null : Burdens[(int)Math.Ceiling(p * Burdens.Count) - 1];
            return new
            {
                wrongNoHit = WrongNo,
                wrongNoUpper95 = Metrics.ErrorUpper95(WrongNo, WrongNo + RightNo),
                Cases,
                RightNo,
                RightHit,
                WrongHit,
                wrongHitUpper95 = Metrics.ErrorUpper95(WrongHit, WrongHit + RightHit),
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
}
