using System.Buffers;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Dates;

namespace Aml.MatchEval;

internal static partial class LayerScreen
{
    private sealed partial class SecondScreenIndex
    {
        internal (FunnelQuery Query, List<LayerPair> Pairs) EvaluateQuery(int qi, CancellationToken token)
        {
            var q = pop.Queries[qi];
            var own = ownIds[qi].Select(i => forms[i]).ToArray();
            var dob = Valid(q.Subject.DateOfBirth, date);
            var members = GatherMembers(q.Subject, own, dob);
            RankMembers(q.Subject, own, members);
            return (q, BuildPairs(q.Subject, own, members, token));
        }

        private Dictionary<int, Member> GatherMembers(ScreenedSubject s, Form[] own, PartialDate? dob)
        {
            var members = new Dictionary<int, Member>();
            Member Include(int pi) => members.TryGetValue(pi, out var m) ? m : members[pi] = new();
            foreach (var hit in baseline.Candidates([], IdentityDecisionPolicy.SearchIdentifications(s)))
                Include(byKey[hit.ProfileKey.ToString()]).DocumentHit = true;
            foreach (var pi in own.SelectMany(RouteKeys).SelectMany(k => names[k])) Include(pi);
            if (dob is { Day: not null } full)
            {
                var tokens = own.SelectMany(f => f.Tokens).ToHashSet(StringComparer.Ordinal);
                foreach (var pi in dates[full].Where(pi => profileForms[pi].Any(id => forms[id].Tokens.Any(tokens.Contains)))) Include(pi);
            }
            GatherDiceMembers(s, own, dob, Include);
            if (dob.HasValue)
                foreach (var pi in own.SelectMany(f => f.Surnames).Distinct().SelectMany(k => surnames[(dob.Value.Year, k)])) Include(pi);
            return members;
        }

        private sealed record DiceQuery(ScreenedSubject Subject, PartialDate? Dob, int[] Counts, Func<int, Member> Include);

        private void GatherDiceMembers(ScreenedSubject s, Form[] own, PartialDate? dob, Func<int, Member> include)
        {
            var counts = ArrayPool<int>.Shared.Rent(forms.Count);
            try
            {
                Array.Clear(counts, 0, forms.Count);
                var query = new DiceQuery(s, dob, counts, include);
                var touched = new List<int>();
                foreach (var f in own)
                {
                    foreach (var id in f.Grams.SelectMany(g => grams[g]))
                        if (++counts[id] == 1) touched.Add(id);
                    ScoreTouchedForms(query, f, touched);
                    touched.Clear();
                }
            }
            finally { ArrayPool<int>.Shared.Return(counts); }
        }

        private void ScoreTouchedForms(DiceQuery query, Form f, List<int> touched)
        {
            foreach (var id in touched)
            {
                var dice = 2d * query.Counts[id] / (f.Grams.Count + forms[id].Grams.Count);
                query.Counts[id] = 0;
                if (dice < config.Floor) continue;
                foreach (var pi in postingsByForm[id].Where(pi => DiceEligible(query.Subject, query.Dob, pi)))
                    query.Include(pi);
            }
        }

        private bool DiceEligible(ScreenedSubject s, PartialDate? dob, int pi)
        {
            var p = pop.Profiles[pi];
            if (s.Gender.HasValue && p.Gender.HasValue && s.Gender != p.Gender) return false;
            return !dob.HasValue || births[pi].Length == 0 || !births[pi].All(d => d.IsMoreThanYearsApart(dob.Value, config.Years));
        }

        private void RankMembers(ScreenedSubject s, Form[] own, Dictionary<int, Member> members)
        {
            foreach (var (pi, m) in members) m.Grade = Grade(own, profileForms[pi].Select(i => forms[i]).ToArray(), config);
            var rank = 0;
            foreach (var (_, m) in members.OrderByDescending(kv => kv.Value.DocumentHit).ThenByDescending(kv => kv.Value.Grade)
                .ThenBy(kv => keys[kv.Key]).ThenBy(kv => pop.Profiles[kv.Key].ProfileKey.ToString(), StringComparer.Ordinal))
                m.Rank = ++rank;
            foreach (var hit in baseline.Candidates(s.Names, IdentityDecisionPolicy.SearchIdentifications(s), organisations: s.IsEntity))
            {
                var pi = byKey[hit.ProfileKey.ToString()];
                (members.TryGetValue(pi, out var m) ? m : members[pi] = new()).BaselineCandidate = true;
            }
        }

        private List<LayerPair> BuildPairs(ScreenedSubject s, Form[] own, Dictionary<int, Member> members, CancellationToken token)
        {
            var result = new List<LayerPair>(members.Count);
            foreach (var (pi, m) in members)
            {
                token.ThrowIfCancellationRequested();
                bool exact = m.Grade == 5;
                if (!exact && !m.BaselineCandidate && (m.Rank == 0 || m.Rank > config.Cap)) continue;
                var p = pop.Profiles[pi];
                var grade = StrictName(own, profileForms[pi].Select(id => forms[id]).ToArray(), config);
                if (!exact && grade is not (StrictGrade.OneError or StrictGrade.SameReading)) continue;
                var identity = IdentityDecisionPolicy.Decide(new(s, p, pop.News?.GetValueOrDefault(p.ProfileKey.ToString()) ?? [], date), IdentityRules.Default);
                bool nameDiffers = (m.Grade is 0 or 2) && own.Length > 0 && profileForms[pi].Length > 0;
                result.Add(new(p.ProfileKey.ToString(), m.Rank, grade, exact, nameDiffers, identity));
            }
            return result;
        }
    }
}
