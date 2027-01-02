using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal static partial class NewsGate
{
    internal static IEnumerable<JsonElement> Parties(JsonElement row) =>
        row.GetProperty("persons").EnumerateArray().Concat(row.GetProperty("orgs").EnumerateArray());

    internal static IEnumerable<string> Forms(Aml.Core.PublicTextReading.NewsModels.NewsModelEntity entity) =>
        entity.OtherForms.Append(entity.Name).Distinct();

    internal static string EventLabel(NewsModelEvent e) => e switch
    {
        { Type: NewsEventType.PriorRecord } => "prior",
        { Certainty: NewsCertainty.Stated } => e.Type.ToString(),
        _ => $"{e.Type}-{e.Certainty}"
    };
    internal static IEnumerable<(Person Anchor, List<string> Names, HashSet<string> Ids)> Profiles(Doc d) =>
        Groups(d).Where(group => group.Names.Any(m => d.Text.Contains(m)));
    private static IEnumerable<(Person Anchor, List<string> Names, HashSet<string> Ids)> Groups(Doc d)
    {
        var done = new HashSet<string>();
        foreach (var p in d.People.Where(p => p.Role == "PER-Suspect" && !done.Contains(p.Id)))
        {
            var group = Connected(d, p);
            var ids = group.Select(g => g.Id).ToHashSet();
            done.UnionWith(ids);
            var names = group.SelectMany(g => g.Forms).Where(m => m.Length > 1).Distinct().ToList();
            yield return (p, names, ids);
        }
    }
    private static List<Person> Connected(Doc d, Person p)
    {
        var group = new List<Person> { p };
        int previous;
        do
        {
            previous = group.Count;
            var next = d.People.Where(q => q.Role.StartsWith("PER-") && !group.Contains(q) &&
                group.Any(g => g.Mentions.Intersect(q.Mentions).Any()));
            group.AddRange(next);
        } while (previous != group.Count);
        return group;
    }
    private sealed record Fact(string Id, string Role, string Label);

    private sealed class Reference
    {
        public HashSet<Fact> Gold { get; } = [];
        public HashSet<Fact> Unknown { get; } = [];
        public HashSet<Fact> Historical { get; } = [];
        public HashSet<Fact> Markers { get; } = [];
        private readonly Dictionary<string, string> roles = [];

        private readonly List<(Fact Fact, string Sentence, string Trigger, bool Prior, int Row)> locations = [];

        internal IEnumerable<(string Sentence, string Trigger, bool Prior, int Row)> Located(HashSet<string> ids, string label) =>
            locations.Where(x => ids.Contains(x.Fact.Id) && x.Fact.Label == label)
                .Select(x => (x.Sentence, x.Trigger, x.Prior, x.Row));

        public IEnumerable<(string Label, bool Historical, IEnumerable<string> Sentences)> Missing(
            HashSet<string> ids, HashSet<string> labels)
        {
            var sites = locations.Where(x => ids.Contains(x.Fact.Id)).ToLookup(x => x.Fact.Label, x => x.Sentence);
            return Gold.Where(f => ids.Contains(f.Id) && !labels.Contains(f.Label)).GroupBy(f => f.Label)
                .Select(g => (g.Key, g.All(f => Historical.Contains(f) || Markers.Contains(f)), sites[g.Key].AsEnumerable()));
        }

        internal readonly List<(Fact Fact, bool Unknown, int Row, string Kind, string? Line)> ReviewSites = [];

        private static readonly string[] Sections = ["persons", "orgs"];
        public bool Review { get; }
        public Reference(JsonElement root, TriggerIndex? index = null, bool review = false)
        {
            Review = review;
            var parties = Sections.Where(key => root.TryGetProperty(key, out _))
                .SelectMany(key => root.GetProperty(key).EnumerateArray());
            foreach (var person in parties)
                roles.Add(person.GetProperty("id").GetString()!, person.GetProperty("party").GetString()!);
            int row = 0;
            foreach (var e in root.GetProperty("events").EnumerateArray())
                AddEvent(e, row++, index);
            Historical.ExceptWith(Gold);
            Gold.UnionWith(Historical);
            Gold.UnionWith(Markers);
            Unknown.ExceptWith(Gold);
        }
        private static string Text(JsonElement e, string field) =>
            e.TryGetProperty(field, out var v) ? v.GetString() ?? "" : "";

        private void AddEvent(JsonElement e, int row, TriggerIndex? index)
        {
            var label = LabelOf(e);
            bool unknown = e.TryGetProperty("undetermined", out var u) && u.GetBoolean();
            bool prior = e.TryGetProperty("prior", out var p) && p.GetBoolean();
            var sentence = unknown ? null : index?.Locate(e.GetProperty("sentence").GetString() ?? "", Text(e, "trigger"));
            var site = Review && sentence is null && index is not null ? index.Review(Text(e, "sentence"), Text(e, "trigger")) : default;
            var facts = Parties(e)
                .Select(o => o.GetString()!).Select(id => new Fact(id, roles[id], label));
            foreach (var fact in facts) Save(fact);
            void Save(Fact fact)
            {
                var targets = prior ? Historical : Gold;
                Add(fact, unknown ? Unknown : targets);
                if (prior) Add(fact with { Label = "prior" }, unknown ? Unknown : Markers);
            }
            void Add(Fact fact, HashSet<Fact> set)
            {
                set.Add(fact);
                if (site.Kind is not null) ReviewSites.Add((fact, unknown, row, site.Kind, site.Line));
                if (sentence is not null) locations.Add((fact, sentence, e.GetProperty("trigger").GetString()!, prior, row));
            }
        }
        private static string LabelOf(JsonElement e)
        {
            var (type, certainty) = (e.GetProperty("type").GetString()!, e.GetProperty("certainty").GetString()!);
            return certainty == "Stated" ? type : $"{type}-{certainty}";
        }
        public HashSet<string> Expected(HashSet<string> ids) => Labels(ids, Gold);
        private static HashSet<string> Labels(HashSet<string> ids, HashSet<Fact> facts) =>
            facts.Where(f => ids.Contains(f.Id)).Select(f => f.Label).ToHashSet();
        public Counts Profile(HashSet<string> ids, HashSet<string> predictions)
        {
            if (!ids.IsSubsetOf(roles.Keys)) throw new InvalidDataException();
            var expected = Expected(ids);
            predictions.ExceptWith(Labels(ids, Unknown).Except(expected));
            return Count(expected, predictions);
        }
    }
    internal readonly record struct Counts(int TP, int FP, int FN)
    {
        public double F1 => 2.0 * TP / Math.Max(1, 2 * TP + FP + FN);
        public bool Pass => 2 * TP > 19 * (FP + FN);
        public static Counts operator +(Counts a, Counts b) => new(a.TP + b.TP, a.FP + b.FP, a.FN + b.FN);
        public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"TP={TP} FP={FP} FN={FN} F1={F1:F6}");
    }

    internal static Counts Count<T>(HashSet<T> gold, HashSet<T> predictions)
    {
        int tp = gold.Count(predictions.Contains);
        return new(tp, predictions.Count - tp, gold.Count - tp);
    }
}
