using System.Text.Json;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using static NewsGate;

internal sealed partial class EventEvaluation(string[] args, Func<Doc, INewsModel> modelFor)
{
    private readonly Func<Doc, INewsModel> model = modelFor;
    private int tp, fp, fn, fpUnlabelled, fnUnfound;
    private readonly Dictionary<string, int[]> perLabel = [];
    private readonly List<string> rows = [], ents = [], fnRows = [], pvs = [];
    internal void Run(List<Doc> docs)
    {
        var identitiesPath = args.FirstOrDefault(a => a.StartsWith("identities=", StringComparison.Ordinal))?[11..];
        using var identities = identitiesPath is null ? null : new StreamWriter(identitiesPath);
        foreach (var d in docs) new Reading(this, d).Score(identities, args);
        Console.WriteLine($"E2E EVENTS: P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F3} (tp {tp} fp {fp}, of which on unlabelled names {fpUnlabelled}; fn {fn}, of which the person has no entity {fnUnfound})");
        if (args.FirstOrDefault(a => a.StartsWith("dump=")) is { } dump) { File.WriteAllLines(dump[5..], rows); File.WriteAllLines(dump[5..] + ".ent", ents); File.WriteAllLines(dump[5..] + ".pv", pvs); File.WriteAllLines(dump[5..] + ".fn", fnRows); }
        if (!args.Contains("perlabel")) return;
        foreach (var (l, c) in perLabel.OrderByDescending(x => x.Value[1] + x.Value[2])) Console.WriteLine($"    {l}: tp {c[0]} fp {c[1]} fn {c[2]}");
    }

    private sealed class Reading(EventEvaluation totals, Doc d)
    {
        private readonly NewsModelReadout r = NewsModelReading.Read(d.Document, [], totals.model(d));
        private readonly Dictionary<string, HashSet<string>> gold = [], pred = [];
        private readonly Dictionary<(string Id, string Label), double> prob = [];
        public void Score(StreamWriter? identities, string[] args)
        {
            foreach (var group in d.Events.GroupBy(e => d.MentionOwners.GetValueOrDefault(e.Mention, "?" + e.Mention)))
                gold.Add(group.Key, group.SelectMany(e => e.Labels).ToHashSet());
            foreach (var en in r.Entities) Entity(en, identities, args);
            foreach (var k in gold.Keys.Union(pred.Keys)) Person(k);
        }
        private void Entity(NewsModelEntity en, StreamWriter? identities, string[] args)
        {
            var id = new[] { en.Name }.Concat(en.OtherForms).Select(f => d.FormOwners.GetValueOrDefault(f)).FirstOrDefault(x => x is not null) ?? "x:" + en.Name;
            var min = double.Parse(args.FirstOrDefault(a => a.StartsWith("min="))?[4..] ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
            if (identities is not null) Identity(identities, en, id);
            totals.ents.Add($"{d.Name}	{(id.StartsWith("x:") ? "x:" + string.Join(",", d.FormOwners.Where(w => w.Key.Contains(en.Name) || en.Name.Contains(w.Key)).Select(w => w.Value + (w.Key.Contains(en.Name) ? "<" : ">") + en.Name.Length).Distinct()) : id)}	{en.Party}	{en.Organisation}	{en.Mentions}	{en.Events.Count}");
            foreach (var v in en.Events) Event(en, id, v);
            (pred.TryGetValue(id, out var q) ? q : pred[id] = []).UnionWith(en.Events.Where(v => v.Probability >= min).Select(v => EventLabel(v)));
        }
        private string Key(string form) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.Name + "\0" + form)));
        private string DumpId(string id) => id.StartsWith("x:", StringComparison.Ordinal) ? "x:" + Key(id) : id;

        private void Identity(StreamWriter identities, NewsModelEntity en, string id)
        {
            identities.WriteLine(JsonSerializer.Serialize(new
            {
                doc = d.Name,
                forms = new[] { en.Name }.Concat(en.OtherForms).Select(Key),
                role = en.Party.ToString(),
                org = en.Organisation,
                events = en.Events.Select(e => new
                {
                    step = EventLabel(e),
                    start = d.Text.IndexOf(e.Quote, StringComparison.Ordinal),
                    size = e.Quote.Length,
                    prob = e.Probability
                }),
                scoreId = DumpId(id)
            }));
        }
        private void Event(NewsModelEntity en, string id, NewsModelEvent v)
        {
            var l0 = EventLabel(v);
            prob[(id, l0)] = Math.Max(prob.GetValueOrDefault((id, l0)), v.Probability);
            var forms0 = new[] { en.Name }.Concat(en.OtherForms).ToList(); var qt = v.Quote;
            bool Same(string gs) => gs.Contains(qt) || qt.Contains(gs.Trim()) || (qt.Length >= 200 && gs.Trim().StartsWith(qt));
            var hid = DumpId(id);
            var gl = d.Events.Where(e => e.Labels.Contains(l0)).ToList();
            totals.pvs.Add(string.Join("	", d.Name, hid, l0, v.Probability.ToString(System.Globalization.CultureInfo.InvariantCulture), forms0.Any(qt.Contains) ? 1 : 0, qt.Length,
                r.Entities.Count(x => !x.Organisation && x.Party == NewsPartyRole.Suspect && new[] { x.Name }.Concat(x.OtherForms).Any(qt.Contains)),
                gl.Any(e => d.MentionOwners.GetValueOrDefault(e.Mention) != id && Same(e.Sentence)) ? 1 : 0,
                gl.Any(e => d.MentionOwners.GetValueOrDefault(e.Mention) != id) ? 1 : 0,
                d.Events.Any(e => d.MentionOwners.GetValueOrDefault(e.Mention) == id && Same(e.Sentence)) ? 1 : 0,
                d.Events.Any(e => Same(e.Sentence)) ? 1 : 0, r.Entities.Count(x => !x.Organisation && x.Party == NewsPartyRole.Suspect), en.Party, d.Text.IndexOf(qt, StringComparison.Ordinal)));
        }
        private void Person(string k)
        {
            var g = gold.GetValueOrDefault(k) ?? []; var q = pred.GetValueOrDefault(k) ?? [];
            var dumpId = DumpId(k);
            foreach (var l in g.Union(prob.Keys.Where(x => x.Id == k).Select(x => x.Label)))
                totals.rows.Add($"{d.Name}\t{dumpId}\t{l}\t{prob.GetValueOrDefault((k, l)).ToString(System.Globalization.CultureInfo.InvariantCulture)}\t{(g.Contains(l) ? 1 : 0)}\t");
            foreach (var l in g.Except(q)) Missing(k, l);
            foreach (var l in g.Union(q))
                totals.Count(l, g.Contains(l), q.Contains(l), k.StartsWith("x:"), pred.ContainsKey(k));
        }
        private void Missing(string k, string l)
        {
            var sents = EventQuestions.Sentences(d.Text);
            var mine = d.Events.Where(e => d.MentionOwners.GetValueOrDefault(e.Mention) == k && e.Labels.Contains(l)).ToList();
            var namedRows = mine.Where(e => e.Sentence.Contains(e.Form)).ToList();
            double best = -1;
            var split = "none";
            foreach (var e in namedRows) Compare(e);

            void Compare(Ev e)
            {
                var pr = totals.model(d).Events([(e.Form, e.Sentence)])[0];
                var pv = pr.Where(x => x.Key == l).Select(x => (double)x.Value).DefaultIfEmpty(0).Max();
                if (pv <= best || double.IsNaN(pv)) return;
                best = pv;
                split = Overlap(sents, e.Sentence);
            }
            totals.fnRows.Add($"{d.Name}	{(k.StartsWith("x:") || k.StartsWith('?') ? "?" : k)}	{l}	{mine.Count}	{namedRows.Count}	{best.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}	{split}	{pred.ContainsKey(k)}");
        }
        private static string Overlap(List<string> sents, string sentence)
        {
            if (sents.Contains(sentence.Trim())) return "same";
            if (sents.Any(x => x.Contains(sentence.Trim()))) return "reader-longer";
            return sents.Any(x => x.Length > 3 && sentence.Contains(x)) ? "reader-shorter" : "other";
        }
    }
    private void Count(string l, bool expected, bool predicted, bool unknown, bool found)
    {
        var c = perLabel.TryGetValue(l, out var a) ? a : perLabel[l] = new int[3];
        if (expected && predicted) { tp++; c[0]++; return; }
        if (predicted) { fp++; c[1]++; fpUnlabelled += unknown ? 1 : 0; return; }
        fn++; c[2]++;
        if (!found) fnUnfound++;
    }
}
