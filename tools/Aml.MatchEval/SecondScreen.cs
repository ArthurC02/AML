using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static class SecondScreen
{
    internal static void Run(FunnelPopulation pop, JsonElement cfg, Action<FunnelQuery, IReadOnlyList<LayerPair>, double[]> consume, CancellationToken token) =>
        LayerScreen.RunSecond(pop, cfg, consume, token);

    internal static bool HasNameOrDocument(FunnelQuery query, SourceProfile profile, JsonElement cfg) =>
        LayerScreen.HasNameOrDocument(query, profile, cfg);

    internal static string ExplainMiss(FunnelQuery query, SourceProfile profile, JsonElement cfg, DateOnly? asOf = null) =>
        LayerScreen.ExplainSecondMiss(query, profile, cfg, asOf ?? new DateOnly(2026, 11, 26));
}

internal static partial class LayerScreen
{
    private static IEnumerable<(bool Reading, string Key)> RouteKeys(Form form) => form.Exact.Select(k => (false, k))
        .Concat(form.Exact.Count == 0 ? [] : form.Readings.Select(k => (true, k)));

    private static PartialDate? Valid(PartialDate? dob, DateOnly date) => dob is { } d && d.IsRealDate(date) ? d : null;

    // Post only keys a query can ask for. The postings hold ordinal positions; per-query intersections use
    // pooled counters. A Profile contributes one row however many of its aliases the five passes reach.
    internal static void RunSecond(FunnelPopulation pop, JsonElement cfg,
        Action<FunnelQuery, IReadOnlyList<LayerPair>, double[]> consume, CancellationToken token, bool strict = false, bool caseStudy = false, bool observable = false)
    {
        var config = Parameters.Read(cfg);
        var date = pop.PublicationDate ?? new DateOnly(2026, 11, 26);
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
            byKey.Add(p.ProfileKey, pi);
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
            keys[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(pop.Profiles[i].ProfileKey)));

        var cases = Enumerable.Range(0, pop.Queries.Count).AsParallel().AsOrdered()
            .WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount)).WithCancellation(token).WithMergeOptions(ParallelMergeOptions.NotBuffered);
        foreach (var row in cases.Select(qi =>
        {
            var start = Stopwatch.GetTimestamp();
            var q = pop.Queries[qi];
            var s = q.Subject;
            var own = ownIds[qi].Select(i => forms[i]).ToArray();
            var dob = Valid(s.DateOfBirth, date);
            var members = new Dictionary<int, Member>();
            Member Get(int pi)
            {
                if (!members.TryGetValue(pi, out var member)) members.Add(pi, member = new());
                return member;
            }
            var docs = IdentityDecisionPolicy.SearchDocuments(s);
            foreach (var d in docs)
                foreach (var hit in baseline.ByDocument(d)) Get(byKey[hit.ProfileKey]).Passes |= 1;
            foreach (var f in own)
                foreach (var k in RouteKeys(f))
                    foreach (var pi in names[k]) Get(pi).Passes |= 2;
            if (dob is { Day: not null } full)
            {
                var tokens = own.SelectMany(f => f.Tokens).ToHashSet(StringComparer.Ordinal);
                foreach (var pi in dates[full])
                    if (profileForms[pi].Any(id => forms[id].Tokens.Any(tokens.Contains))) Get(pi).Passes |= 4;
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
                            Get(pi).Passes |= 8;
                        }
                    }
                    touched.Clear();
                }
            }
            finally { ArrayPool<int>.Shared.Return(counts); }
            if (dob.HasValue)
                foreach (var k in own.SelectMany(f => f.Surnames).Distinct())
                    foreach (var pi in surnames[(dob.Value.Year, k)]) Get(pi).Passes |= 16;
            var l1 = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            start = Stopwatch.GetTimestamp();
            foreach (var (pi, m) in members) m.Name = Grade(own, profileForms[pi].Select(i => forms[i]).ToArray(), config);
            var rank = 0;
            foreach (var (pi, m) in members.OrderByDescending(kv => (kv.Value.Passes & 1) != 0).ThenByDescending(kv => kv.Value.Name.Grade)
                .ThenBy(kv => keys[kv.Key]).ThenBy(kv => pop.Profiles[kv.Key].ProfileKey, StringComparer.Ordinal)) m.Rank = ++rank;
            var l2 = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            foreach (var hit in baseline.Candidates(s.Names, docs)) Get(byKey[hit.ProfileKey]).Baselines = 1;
            if (caseStudy && !observable)
                foreach (var key in q.Own.Keys)
                {
                    int pi = byKey[key];
                    var member = Get(pi);
                    if (member.Rank == 0) member.Name = Grade(own, profileForms[pi].Select(i => forms[i]).ToArray(), config);
                }
            var result = new List<LayerPair>(members.Count);
            double l3 = 0, strictMs = 0;
            foreach (var (pi, m) in members)
            {
                token.ThrowIfCancellationRequested();
                var p = pop.Profiles[pi];
                var doc = (m.Passes & 1) != 0;
                var retained = m.Rank > 0 && m.Rank <= config.Cap && (strict || doc || m.Name.Grade > 0);
                if (caseStudy && ((!observable && q.Own.ContainsKey(p.ProfileKey)) || m.Baselines != 0 || m.Name.Grade == 5)) retained = true;
                if (!retained && m.Baselines == 0)
                {
                    result.Add(new(p.ProfileKey, m.Passes, 0, m.Name.Grade, doc, m.Rank, "", "REVIEW", 0, [], "", "", false, "",
                        ExactName: m.Name.Grade == 5));
                    continue;
                }
                var evaluationStart = strict && retained ? Stopwatch.GetTimestamp() : 0;
                bool split = retained && m.Name.Grade >= 4 && profileForms[pi].Length > 1 &&
                    profileForms[pi].Any(id => Grade([forms[aliases[m.Name.B]]], [forms[id]], config).Grade == 0);
                var evaluated = Evaluate(s, p, pop.News?.GetValueOrDefault(p.ProfileKey) ?? [], date, m, retained, out var ms, second: true, splitNames: split);
                if (strict && retained)
                {
                    var clock = Stopwatch.GetTimestamp();
                    var grade = StrictName(own, profileForms[pi].Select(id => forms[id]).ToArray(), config, out var fragment, out var crossScript);
                    evaluated = evaluated with
                    {
                        Strict = grade,
                        CrossScript = crossScript,
                        EvaluationMs = Stopwatch.GetElapsedTime(evaluationStart, clock).TotalMilliseconds,
                        DayFragment = fragment && dob is { Day: not null } fullDay && births[pi].Contains(fullDay)
                    };
                    strictMs += Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                }
                result.Add(evaluated);
                if (retained) l3 += ms;
            }
            return (q, result, times: new[] { l1, l2, l3, strictMs });
        })) consume(row.q, row.result, row.times);
    }

    internal static string ExplainSecondMiss(FunnelQuery q, SourceProfile p, JsonElement cfg, DateOnly date)
    {
        var config = Parameters.Read(cfg);
        var s = q.Subject;
        var a = Forms(s.Names, config);
        var b = Forms(p.Names, config);
        bool sharedToken = a.SelectMany(f => f.Tokens).Intersect(b.SelectMany(f => f.Tokens)).Any();
        var dob = Valid(s.DateOfBirth, date);
        var births = p.DatesOfBirth.Where(d => d.IsRealDate(date)).ToArray();
        bool sharedYear = dob.HasValue && births.Any(d => d.Year == dob.Value.Year);
        var day = dob is { Day: not null } d && births.Contains(d);
        var gender = s.Gender.HasValue && p.Gender.HasValue && s.Gender != p.Gender;
        var far = dob.HasValue && births.Length > 0 && births.All(d => d.IsMoreThanYearsApart(dob.Value, config.Years));
        var close = a.Any(x => b.Any(y => Dice(x, y) >= config.Floor));
        return string.Join('/', "no-document-or-name-key", day ? sharedToken ? "day-token-present" : "day-no-token" : "no-shared-full-day",
            gender ? "gender-incompatible" : far ? "birth-incompatible" : close ? "dice-met" : "dice-below-floor",
            sharedYear ? "year-no-surname-key" : "no-shared-year");
    }
}
