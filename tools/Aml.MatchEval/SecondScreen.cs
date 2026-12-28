using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.MatchEval;

internal static partial class LayerScreen
{
    private static IEnumerable<(bool Reading, string Key)> RouteKeys(Form form) => form.Exact.Select(k => (false, k))
        .Concat(form.Exact.Count == 0 ? [] : form.Readings.Select(k => (true, k)));

    private static PartialDate? Valid(PartialDate? dob, DateOnly date) => dob is { } d && d.IsRealDate(date) ? d : null;

    internal static void RunSecond(FunnelPopulation pop, JsonElement cfg,
        Action<FunnelQuery, IReadOnlyList<LayerPair>> consume, CancellationToken token)
    {
        var index = new SecondScreenIndex(pop, Parameters.Read(cfg), token);
        var cases = Enumerable.Range(0, pop.Queries.Count).AsParallel().AsOrdered()
            .WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount)).WithCancellation(token).WithMergeOptions(ParallelMergeOptions.NotBuffered);
        foreach (var row in cases.Select(qi => index.EvaluateQuery(qi, token)))
            consume(row.Query, row.Pairs);
    }

    private sealed partial class SecondScreenIndex
    {
        private readonly FunnelPopulation pop;
        private readonly Parameters config;
        private readonly DateOnly date;
        private readonly Dictionary<string, int> aliases = new(StringComparer.Ordinal);
        private readonly List<Form> forms = [];
        private readonly List<List<int>> postingsByForm = [];
        private readonly Dictionary<string, List<int>> grams = new(StringComparer.Ordinal);
        private readonly Dictionary<(bool, string), List<int>> names = [];
        private readonly Dictionary<(int, string), List<int>> surnames = [];
        private readonly Dictionary<PartialDate, List<int>> dates = [];
        private readonly HashSet<string> documentNumbers = new(StringComparer.Ordinal);
        private readonly int[][] ownIds;
        private readonly int[][] profileForms;
        private readonly PartialDate[][] births;
        private readonly Dictionary<string, int> byKey;
        private readonly ProfileIndex baseline;
        private readonly ulong[] keys;

        internal SecondScreenIndex(FunnelPopulation pop, Parameters config, CancellationToken token)
        {
            this.pop = pop;
            this.config = config;
            date = pop.AnalysisDate;
            ownIds = new int[pop.Queries.Count][];
            profileForms = new int[pop.Profiles.Count][];
            births = new PartialDate[pop.Profiles.Count][];
            byKey = new Dictionary<string, int>(pop.Profiles.Count, StringComparer.Ordinal);
            IndexQueries();
            baseline = new ProfileIndex(IndexProfiles(token));
            keys = pop.Profiles.Select(p => BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(p.ProfileKey.ToString())))).ToArray();
        }

        private int AddForm(string name)
        {
            if (aliases.TryGetValue(name, out var id)) return id;
            id = forms.Count;
            aliases.Add(name, id);
            forms.Add(MakeForm(name, config));
            postingsByForm.Add([]);
            return id;
        }

        private int[] Ids(IReadOnlyList<string> raw) =>
            [.. raw.Distinct(StringComparer.Ordinal).Where(NameComparison.IsName).Select(AddForm).Where(i => forms[i].Key.Length > 0)];

        private void IndexQueries()
        {
            for (int qi = 0; qi < pop.Queries.Count; qi++)
                IndexQuery(qi, pop.Queries[qi].Subject);
        }

        private void IndexQuery(int qi, ScreenedSubject subject)
        {
            ownIds[qi] = Ids(subject.Names);
            var dob = Valid(subject.DateOfBirth, date);
            if (dob is { Day: not null } full) dates.TryAdd(full, []);
            foreach (var f in ownIds[qi].Select(id => forms[id]))
            {
                foreach (var gram in f.Grams) grams.TryAdd(gram, []);
                foreach (var k in RouteKeys(f)) names.TryAdd(k, []);
                if (dob.HasValue) foreach (var key in f.Surnames) surnames.TryAdd((dob.Value.Year, key), []);
            }
            foreach (var d in IdentityDecisionPolicy.SearchIdentifications(subject))
                if (IdentificationNumbers.ComparableKey(d.Number, d.Type) is { } number) documentNumbers.Add(number);
        }

        private List<SourceProfile> IndexProfiles(CancellationToken token)
        {
            var baselinePool = new List<SourceProfile>();
            for (var pi = 0; pi < pop.Profiles.Count; pi++)
            {
                token.ThrowIfCancellationRequested();
                if (IndexProfile(pi, pop.Profiles[pi])) baselinePool.Add(pop.Profiles[pi]);
            }
            return baselinePool;
        }

        private bool IndexProfile(int pi, SourceProfile p)
        {
            byKey.Add(p.ProfileKey.ToString(), pi);
            var ids = profileForms[pi] = Ids(p.Names);
            var bd = births[pi] = [.. p.DatesOfBirth.Where(d => d.IsRealDate(date)).Distinct()];
            foreach (var d in bd.Where(dates.ContainsKey)) dates[d].Add(pi);
            bool nameHit = ids.Select(id => IndexProfileForm(pi, id, bd)).Aggregate(false, (a, b) => a || b);
            return nameHit || (p.Identifications ?? []).Any(d => IdentificationNumbers.ComparableKey(d.Number, d.Type) is { } n && documentNumbers.Contains(n));
        }

        private bool IndexProfileForm(int pi, int id, PartialDate[] bd)
        {
            var f = forms[id];
            var holders = postingsByForm[id];
            if (holders.Count == 0)
                foreach (var g in f.Grams.Where(grams.ContainsKey)) grams[g].Add(id);
            holders.Add(pi);
            bool nameHit = false;
            foreach (var k in RouteKeys(f).Where(names.ContainsKey))
            {
                names[k].Add(pi);
                nameHit = true;
            }
            foreach (var (d, k) in bd.SelectMany(d => f.Surnames.Select(k => (d, k))))
                if (surnames.TryGetValue((d.Year, k), out var posting)) posting.Add(pi);
            return nameHit;
        }
    }
}
