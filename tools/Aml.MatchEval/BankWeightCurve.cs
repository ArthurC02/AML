using System.Globalization;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.MatchEval;

internal sealed class BankWeightCurve
{
    private readonly Dictionary<(IdentityDecision Decision, int Edge), Bucket> _upper = [];
    private readonly Dictionary<(IdentityDecision Decision, int Edge), Bucket> _lower = [];

    private sealed class Bucket
    {
        public long Concluded;
        public long Opposite;
        public long Blocked;
    }

    internal void Add(IdentityDecision decision, double weight, bool canMatch, bool canReject, bool bankMatch)
    {
        Record(_upper, (decision, checked((int)Math.Floor(weight))), canMatch, !bankMatch);
        Record(_lower, (decision, checked((int)Math.Ceiling(weight))), canReject, bankMatch);
    }

    private static void Record(Dictionary<(IdentityDecision, int), Bucket> changes, (IdentityDecision, int) key, bool allowed, bool opposite)
    {
        if (!changes.TryGetValue(key, out var bucket)) changes[key] = bucket = new Bucket();
        if (!allowed)
        {
            bucket.Blocked++;
            return;
        }
        bucket.Concluded++;
        if (opposite) bucket.Opposite++;
    }

    internal void Complete(BankCounts counts)
    {
        if (_upper.Count == 0) return;
        var first = _upper.Keys.Min(k => k.Edge);
        var last = _lower.Keys.Max(k => k.Edge);
        var edges = Enumerable.Range(first, last - first + 1);
        foreach (var decision in Enum.GetValues<IdentityDecision>())
        {
            Write(counts, "NO_MATCH", decision, edges, _lower);
            Write(counts, "MATCH", decision, edges.Reverse(), _upper);
        }
    }

    private static void Write(BankCounts counts, string rule, IdentityDecision decision, IEnumerable<int> thresholds,
        Dictionary<(IdentityDecision, int), Bucket> changes)
    {
        long concluded = 0, opposite = 0, blocked = 0;
        var prefix = $"pair/weight-curve/{rule}/{EnumCodes.Code(decision)}/";
        foreach (var edge in thresholds)
        {
            if (changes.TryGetValue((decision, edge), out var added))
            {
                concluded += added.Concluded;
                opposite += added.Opposite;
                blocked += added.Blocked;
            }
            var key = prefix + edge.ToString(CultureInfo.InvariantCulture);
            counts.Add(key + "/concluded", concluded);
            counts.Add(key + "/opposite", opposite);
            counts.Add(key + "/blocked", blocked);
        }
    }
}
