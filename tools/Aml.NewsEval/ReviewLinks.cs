using System.Text.Json;
using Placement = TriggerIndex.Placement;

internal static partial class NewsGate
{
    private sealed record Peer(int Row, int Candidates, string Relation);
    private sealed record ReviewLink(int Row, int Candidates, Peer[] Peers);
    private sealed record LinkSummary(string Reason, string Site, bool UnnamedAdjacent, string Relation, ReviewLink[] Links);

    private static string Relation(Placement[] left, Placement[] right)
    {
        if (left.Length == 0 || right.Length == 0) return "missing";
        if (left.Intersect(right).Any())
            return left.Length == 1 && right.Length == 1 ? "equal" : "possible";
        if (left.Any(a => right.Any(b => a.Start < b.End && b.Start < a.End))) return "overlap";
        if (left.Length != 1 || right.Length != 1 || left[0].Sentence < 0 || right[0].Sentence < 0)
            return "apart";
        return left[0].Sentence == right[0].Sentence ? "apart-same-line" : "apart-lines";
    }

    private static SortedDictionary<string, LinkSummary> ReviewLinks(Doc doc, JsonElement root, DevelopmentRow row)
    {
        SortedDictionary<string, LinkSummary> result = new(StringComparer.Ordinal);
        if (row.Context.Count == 0) return result;
        var builder = new LinkBuilder(doc, root);
        foreach (var (key, item) in row.Context)
            result.Add(key, builder.Summarize(item, row.UnnamedAdjacent.Contains(key)));
        return result;
    }

    private sealed class LinkBuilder(Doc doc, JsonElement root)
    {
        private readonly TriggerIndex index = new(doc.Text);
        private readonly JsonElement events = root.GetProperty("events");
        private readonly Dictionary<int, OwnerContrast> groups = OwnerContrasts(doc, root).SelectMany(g => g.Rows.Select(n => (n, g))).ToDictionary(x => x.n, x => x.g);
        private readonly Dictionary<int, Placement[]> cache = [];

        internal LinkSummary Summarize(ReviewItem item, bool unnamedAdjacent)
        {
            var links = item.Rows.Select(n =>
            {
                var current = Positions(n);
                var peers = groups[n].Rows.Except(item.Rows)
                    .Where(i => !events[i].TryGetProperty("undetermined", out var flag) || !flag.GetBoolean())
                    .Select(i => new Peer(i, Positions(i).Length, Relation(current, Positions(i)))).ToArray();
                return new ReviewLink(n, current.Length, peers);
            }).ToArray();
            var kinds = links.SelectMany(l => l.Peers.Select(p => p.Relation).DefaultIfEmpty("no-peer")).Distinct().ToArray();
            return new(item.Reason, item.Site, unnamedAdjacent, kinds.Length == 1 ? kinds[0] : "mixed", links);
        }

        private Placement[] Positions(int n)
        {
            if (cache.TryGetValue(n, out var positions)) return positions;
            var e = events[n];
            return cache[n] = index.Placements(e.TryGetProperty("sentence", out var s) ? s.GetString() ?? "" : "",
                e.TryGetProperty("trigger", out var t) ? t.GetString() ?? "" : "");
        }
    }

    private static void ReportLinks(IEnumerable<DevelopmentRow> rows, Dictionary<string, SortedDictionary<string, LinkSummary>> links)
    {
        Console.WriteLine("quarantine reason relation keys families named competing unnamed unlocated unnamed-adjacent");
        var items = rows.SelectMany(r => links[r.Key].Values.Select(v => (Quarantine: r.Features.ContainsKey("quarantine"), r.Family, v)));
        foreach (var g in items.GroupBy(p => (p.Quarantine, p.v.Reason, p.v.Relation))
                     .OrderBy(g => g.Key.Quarantine).ThenBy(g => g.Key.Reason, StringComparer.Ordinal)
                     .ThenBy(g => g.Key.Relation, StringComparer.Ordinal))
        {
            int Sites(string name) => g.Count(p => p.v.Site == name);
            Console.WriteLine($"{g.Key.Quarantine} {g.Key.Reason} {g.Key.Relation} {g.Count()} {g.DistinctBy(p => p.Family).Count()} " +
                $"{Sites("named")} {Sites("competing")} {Sites("unnamed")} {Sites("unlocated")} {g.Count(p => p.v.UnnamedAdjacent)}");
        }
    }

    private const string LinkFixture = """
        {
          "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Suspect"}],
          "events":[
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa x","trigger":"x","undetermined":true},
            {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"aa x","trigger":"x"},
            {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"bb y","trigger":"y"},
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb y","trigger":"y","undetermined":true},
            {"type":"Arrest","certainty":"Reported","persons":["a"],"orgs":[],"sentence":"bb y","trigger":"y","undetermined":true},
            {"type":"Arrest","certainty":"Stated","prior":true,"persons":["b"],"orgs":[],"sentence":"aa x","trigger":"x"},
            {"type":"Arrest","certainty":"Reported","persons":["b"],"orgs":[],"sentence":"bb y","trigger":"y","undetermined":true},
            {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa","trigger":"a"},
            {"type":"Bail","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"a x","trigger":"a"}
          ]
        }
        """;

    private static void LinkSelfTest()
    {
        CheckLinkRelations();
        CheckLinkDocument();
    }

    private static void CheckLinkRelations()
    {
        var index = new TriggerIndex("aaｘxx。aa y。");
        var all = index.Placements("xx", "x");
        var first = index.Placements("aa x", "x");
        var next = index.Placements("aa xx", "xx");
        var other = index.Placements("aa y", "y");
        if (all is not [{ Start: 2, End: 3 }, { Start: 3, End: 4 }, { Start: 4, End: 5 }] ||
            index.Placements("", "x").Length != 0 || index.Placements("xx", "").Length != 0 ||
            Relation(first, first) != "equal" || Relation(first, all) != "possible" ||
            Relation(first, next) != "overlap" || Relation(first, [all[1]]) != "apart-same-line" ||
            Relation(first, other) != "apart-lines" || Relation(all, other) != "apart" ||
            Relation(first, index.Placements("x。aa", "。a")) != "apart" ||
            Relation(index.Placements("z", "z"), first) != "missing") throw new InvalidDataException();
    }

    private static void CheckLinkDocument()
    {
        var doc = new Doc("sample", "aa x。bb y。", [], [
            new("a", "PER-Suspect", ["aa"]), new("b", "PER-Suspect", ["bb"])], []);
        using var fixture = JsonDocument.Parse(LinkFixture);
        var root = fixture.RootElement;
        var row = Describe("dev", doc, new Reference(root, new TriggerIndex(doc.Text), review: true), _ => "x", review: true);
        var links = ReviewLinks(doc, root, row);
        if (links.Count != 4 || links.Values.Count(x => x.Relation == "no-peer") != 2 ||
            links.Values.Single(x => x.UnnamedAdjacent).Links is not [{ Row: 4, Peers.Length: 0 }] ||
            links.Values.Single(x => x.Reason == "unlocated") is not
            { Relation: "possible", Links: [{ Row: 7, Candidates: 2, Peers: [{ Row: 8, Candidates: 1 }] }] } ||
            links.Values.Single(x => x.Relation == "mixed").Links is not
                [{ Row: 0, Peers: [{ Row: 1, Relation: "equal" }, { Row: 2, Relation: "apart-lines" }] },
                { Row: 3, Peers: [{ Row: 1, Relation: "apart-lines" }, { Row: 2, Relation: "equal" }] }])
            throw new InvalidDataException();
    }
}
