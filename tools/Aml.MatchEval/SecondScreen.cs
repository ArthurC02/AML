using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.MatchEval;

internal static partial class LayerScreen
{
    private static IEnumerable<(bool Reading, string Key)> RouteKeys(Form form) => form.Exact.Select(k => (false, k))
        .Concat(form.Exact.Count == 0 ? [] : form.Readings.Select(k => (true, k)));

    private static PartialDate? Valid(PartialDate? dob, DateOnly date) => dob is { } d && d.IsRealDate(date) ? d : null;

    // Post only keys a query can ask for. The postings hold ordinal positions; per-query intersections use
    // pooled counters. A Profile contributes one row however many of its aliases the five passes reach.
    internal static void RunSecond(FunnelPopulation pop, JsonElement cfg,
        Action<FunnelQuery, IReadOnlyList<LayerPair>> consume, CancellationToken token)
    {
        var config = Parameters.Read(cfg);
        var date = pop.AnalysisDate;
        var aliases = new Dictionary<string, int>(StringComparer.Ordinal);
        var forms = new List<Form>();
        var postingsByForm = new List<List<int>>();
        var grams = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var names = new Dictionary<(bool, string), List<int>>();
        var surnames = new Dictionary<(int, string), List<int>>();
        var dates = new Dictionary<PartialDate, List<int>>();
        var documentNumbers = new HashSet<string>(StringComparer.Ordinal);

        int AddForm(string name)
        {
            if (aliases.TryGetValue(name, out var id)) return id;
            id = forms.Count;
            var f = MakeForm(name, config);
            aliases.Add(name, id);
            forms.Add(f);
            postingsByForm.Add([]);
            return id;
        }
        int[] Ids(IReadOnlyList<string> raw) =>
            [.. raw.Distinct(StringComparer.Ordinal).Where(NameComparison.IsName).Select(AddForm).Where(i => forms[i].Key.Length > 0)];
        var ownIds = new int[pop.Queries.Count][];
        for (int qi = 0; qi < pop.Queries.Count; qi++)
        {
            var subject = pop.Queries[qi].Subject;
            ownIds[qi] = Ids(subject.Names);
            var dob = Valid(subject.DateOfBirth, date);
            if (dob is { Day: not null } full) dates.TryAdd(full, []);
            foreach (var id in ownIds[qi])
            {
                var f = forms[id];
                foreach (var gram in f.Grams) grams.TryAdd(gram, []);
                foreach (var k in RouteKeys(f)) names.TryAdd(k, []);
                if (dob.HasValue)
                    foreach (var key in f.Surnames) surnames.TryAdd((dob.Value.Year, key), []);
            }
            foreach (var d in IdentityDecisionPolicy.SearchDocuments(subject))
                if (DocumentNumbers.ComparableKey(d.Number, d.Type) is { } number) documentNumbers.Add(number);
        }

        var profileForms = new int[pop.Profiles.Count][];
        var births = new PartialDate[pop.Profiles.Count][];
        var baselinePool = new List<SourceProfile>();
        var byKey = new Dictionary<string, int>(pop.Profiles.Count, StringComparer.Ordinal);
        for (var pi = 0; pi < pop.Profiles.Count; pi++)
        {
            token.ThrowIfCancellationRequested();
            var p = pop.Profiles[pi];
            byKey.Add(p.ProfileKey.ToString(), pi);
            var ids = profileForms[pi] = Ids(p.Names);
            var bd = births[pi] = [.. p.DatesOfBirth.Where(d => d.IsRealDate(date)).Distinct()];
            foreach (var d in bd)
                if (dates.TryGetValue(d, out var onDate)) onDate.Add(pi);
            bool nameHit = false;
            foreach (var id in ids)
            {
                var f = forms[id];
                var holders = postingsByForm[id];
                if (holders.Count == 0)
                    foreach (var g in f.Grams)
                        if (grams.TryGetValue(g, out var posting)) posting.Add(id);
                holders.Add(pi);
                foreach (var k in RouteKeys(f))
                    if (names.TryGetValue(k, out var posting))
                    {
                        posting.Add(pi);
                        nameHit = true;
                    }
                foreach (var d in bd)
                    foreach (var k in f.Surnames)
                        if (surnames.TryGetValue((d.Year, k), out var posting)) posting.Add(pi);
            }
            if (nameHit || (p.Documents ?? []).Any(d => DocumentNumbers.ComparableKey(d.Number, d.Type) is { } n && documentNumbers.Contains(n)))
                baselinePool.Add(p);
        }
        // Candidates uses only comparable documents and the exact/reading tiers. Every Profile that could meet
        // any query through those routes is included; the product still makes every route/confirmation decision.
        var baseline = new ProfileIndex(baselinePool);
        var keys = new ulong[pop.Profiles.Count];
        for (var i = 0; i < keys.Length; i++)
            keys[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(pop.Profiles[i].ProfileKey.ToString())));

        var cases = Enumerable.Range(0, pop.Queries.Count).AsParallel().AsOrdered()
            .WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount)).WithCancellation(token).WithMergeOptions(ParallelMergeOptions.NotBuffered);
        foreach (var row in cases.Select(qi =>
        {
            var q = pop.Queries[qi];
            var s = q.Subject;
            var own = ownIds[qi].Select(i => forms[i]).ToArray();
            var dob = Valid(s.DateOfBirth, date);
            var members = new Dictionary<int, Member>();
            Member Include(int pi)
            {
                if (!members.TryGetValue(pi, out var member)) members.Add(pi, member = new());
                return member;
            }
            var docs = IdentityDecisionPolicy.SearchDocuments(s);
            foreach (var d in docs)
                foreach (var hit in baseline.ByDocument(d)) Include(byKey[hit.ProfileKey.ToString()]).DocumentHit = true;
            foreach (var f in own)
                foreach (var k in RouteKeys(f))
                    foreach (var pi in names[k]) Include(pi);
            if (dob is { Day: not null } full)
            {
                var tokens = own.SelectMany(f => f.Tokens).ToHashSet(StringComparer.Ordinal);
                foreach (var pi in dates[full])
                    if (profileForms[pi].Any(id => forms[id].Tokens.Any(tokens.Contains))) Include(pi);
            }
            var counts = ArrayPool<int>.Shared.Rent(forms.Count);
            try
            {
                // Pooled buffers can contain another renter's data. Clear once, then clear only touched slots per alias.
                Array.Clear(counts, 0, forms.Count);
                var touched = new List<int>();
                foreach (var f in own)
                {
                    foreach (var gram in f.Grams)
                        foreach (var id in grams[gram])
                            if (++counts[id] == 1) touched.Add(id);
                    foreach (var id in touched)
                    {
                        var dice = 2d * counts[id] / (f.Grams.Count + forms[id].Grams.Count);
                        counts[id] = 0;
                        if (dice < config.Floor) continue;
                        foreach (var pi in postingsByForm[id])
                        {
                            var p = pop.Profiles[pi];
                            if (s.Gender.HasValue && p.Gender.HasValue && s.Gender != p.Gender) continue;
                            if (dob.HasValue && births[pi].Length > 0 && births[pi].All(d => d.IsMoreThanYearsApart(dob.Value, config.Years))) continue;
                            Include(pi);
                        }
                    }
                    touched.Clear();
                }
            }
            finally { ArrayPool<int>.Shared.Return(counts); }
            if (dob.HasValue)
                foreach (var k in own.SelectMany(f => f.Surnames).Distinct())
                    foreach (var pi in surnames[(dob.Value.Year, k)]) Include(pi);
            foreach (var (pi, m) in members) m.Grade = Grade(own, profileForms[pi].Select(i => forms[i]).ToArray(), config);
            var rank = 0;
            foreach (var (pi, m) in members.OrderByDescending(kv => kv.Value.DocumentHit).ThenByDescending(kv => kv.Value.Grade)
                .ThenBy(kv => keys[kv.Key]).ThenBy(kv => pop.Profiles[kv.Key].ProfileKey.ToString(), StringComparer.Ordinal)) m.Rank = ++rank;
            foreach (var hit in ListSearch.Candidates(baseline, s, IdentityDecisionPolicy.SearchDocuments(s))) Include(byKey[hit.ProfileKey.ToString()]).BaselineCandidate = true;
            var result = new List<LayerPair>(members.Count);
            foreach (var (pi, m) in members)
            {
                token.ThrowIfCancellationRequested();
                bool exact = m.Grade == 5;
                if (!exact && !m.BaselineCandidate && (m.Rank == 0 || m.Rank > config.Cap)) continue;
                var p = pop.Profiles[pi];
                var grade = StrictName(own, profileForms[pi].Select(id => forms[id]).ToArray(), config);
                // Only exact names and one near name can be attached to the corrected Case.
                if (!exact && grade is not (StrictGrade.OneError or StrictGrade.SameReading)) continue;
                var identity = IdentityDecisionPolicy.Decide(new(s, p, pop.News?.GetValueOrDefault(p.ProfileKey.ToString()) ?? [], date));
                bool nameDiffers = (m.Grade is 0 or 2) && own.Length > 0 && profileForms[pi].Length > 0;
                result.Add(new(p.ProfileKey.ToString(), m.Rank, grade, exact, nameDiffers, identity));
            }
            return (q, result);
        })) consume(row.q, row.result);
    }
}
