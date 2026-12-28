using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static partial class NewsGate
{
    private sealed record RosterSite(int Start, int End, int Sentence, int[] Rows, string[] Keys);
    private sealed record RosterPair(int Left, int Right, string Relation, string[] Nonlocal);
    private sealed record RosterGroup(string Type, RosterSite[] Sites, SortedDictionary<string, int[]> Mentions, RosterPair[] Pairs);

    private const string RosterFixture = """
        {"events":[
          {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"xx","trigger":"xx"},
          {"type":"Bail","certainty":"Stated","persons":["c"],"orgs":[],"sentence":"xx","trigger":"xx"},
          {"type":"Bail","certainty":"Stated","persons":["b","c"],"orgs":[],"sentence":"bb yy","trigger":"yy"},
          {"type":"Bail","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"zz","trigger":"zz"},
          {"type":"Bail","certainty":"Stated","persons":["b"],"orgs":[],"undetermined":true,"prior":true},
          {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"xx","trigger":"xx"},
          {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"zz","trigger":"zz"},
          {"type":"Arrest","certainty":"Stated","persons":["c"],"orgs":[],"undetermined":true}
        ]}
        """;

    private static RosterPair CompareSites(RosterSite[] sites, int left, int right, SortedDictionary<string, int[]> mentions)
    {
        var a = sites[left];
        var b = sites[right];
        var x = a.Keys.Except(b.Keys).ToArray();
        var y = b.Keys.Except(a.Keys).ToArray();
        string relation = (x.Length, y.Length) switch
        {
            (0, 0) => "equal",
            (0, _) or (_, 0) => "nested",
            _ => a.Keys.Intersect(b.Keys).Any() ? "partial" : "disjoint"
        };
        var remote = x.Where(k => !mentions[k].Contains(a.Sentence))
            .Concat(y.Where(k => !mentions[k].Contains(b.Sentence))).Order(StringComparer.Ordinal).ToArray();
        return new(left, right, relation, remote);
    }

    private static RosterGroup[] RosterGroups(Doc doc, JsonElement root, string key)
    {
        var profiles = Profiles(doc).ToList();
        if (profiles.Count < 2) return [];
        var sentences = EventQuestions.Sentences(doc.Text);
        var groups = SourceGroups(doc, root, profiles.Select(p => p.Ids).ToList());
        return groups.OrderBy(g => g.Key.Type, StringComparer.Ordinal)
            .Select(g => BuildRosterGroup(g.Key, g.Value, key, profiles, sentences))
            .OfType<RosterGroup>().ToArray();
    }

    private static RosterGroup? BuildRosterGroup((string Type, string Certainty, bool Prior) group, List<SourceRow> rows,
        string key, List<(Person Anchor, List<string> Names, HashSet<string> Ids)> profiles, List<string> sentences)
    {
        if (group.Prior || group.Certainty != "Stated" || rows.Count < 2) return null;
        var owners = rows.SelectMany(r => r.Owners).Distinct().ToList();
        if (Pattern(rows, profiles.Count, owners.Count) is "unknown-only" or "unknown" or "unlocated" or "overlap")
            return null;
        string OwnerKey(int owner) => Digest($"{key}\n{profiles[owner].Anchor.Id}\n{group.Type}");
        var sites = rows.GroupBy(r => r.Position!.Value).OrderBy(g => g.Key.Start)
            .Select(g => new RosterSite(g.Key.Start, g.Key.End, sentences.IndexOf(g.Key.Line),
                g.Select(r => r.Row).ToArray(), g.SelectMany(r => r.Owners).Distinct().Select(OwnerKey).Order(StringComparer.Ordinal).ToArray()))
            .ToArray();
        if (sites.Length < 2) return null;
        var mentions = RosterMentions(owners, profiles, sentences, OwnerKey);
        var pairs = Enumerable.Range(0, sites.Length)
            .SelectMany(i => Enumerable.Range(i + 1, sites.Length - i - 1).Select(j => CompareSites(sites, i, j, mentions))).ToArray();
        return new(group.Type, sites, mentions, pairs);
    }

    private static SortedDictionary<string, int[]> RosterMentions(List<int> owners,
        List<(Person Anchor, List<string> Names, HashSet<string> Ids)> profiles, List<string> sentences, Func<int, string> ownerKey)
    {
        SortedDictionary<string, int[]> mentions = new(StringComparer.Ordinal);
        foreach (int owner in owners)
            mentions.Add(ownerKey(owner), Enumerable.Range(0, sentences.Count).Where(i => HasName(sentences[i], profiles[owner].Names)).ToArray());
        return mentions;
    }

    private static void ReportRosters(List<DevelopmentRow> rows, Dictionary<string, RosterGroup[]> rosters)
    {
        Console.WriteLine("quarantine relation pairs nonlocal families keys sameSentence");
        foreach (var g in rows.SelectMany(r => rosters[r.Key].SelectMany(group => group.Pairs.Select(p => (Row: r, Pair: p, Group: group))))
            .GroupBy(x => (Quarantine: x.Row.Features.ContainsKey("quarantine"), x.Pair.Relation)))
        {
            var remote = g.Where(x => x.Pair.Nonlocal.Length > 0).ToList();
            int same = remote.Count(x => x.Group.Sites[x.Pair.Left].Sentence == x.Group.Sites[x.Pair.Right].Sentence);
            Console.WriteLine($"{g.Key.Quarantine} {g.Key.Relation} {g.Count()} {remote.Count} " +
                $"{remote.Select(x => x.Row.Family).Distinct().Count()} {remote.SelectMany(x => x.Pair.Nonlocal).Distinct().Count()} {same}");
        }
    }

    private static void RosterSelfTest()
    {
        var doc = new Doc("sample", "aa。xx。bb yy。cc。zz。", [],
            [new("a", "PER-Suspect", ["aa"]), new("b", "PER-Suspect", ["bb"]), new("c", "PER-Suspect", ["cc"])], []);
        using var fixture = JsonDocument.Parse(RosterFixture);
        var group = RosterGroups(doc, fixture.RootElement, "doc").Single();
        string a = Digest("doc\na\nBail");
        if (group.Type != "Bail" || group.Sites is not [{ Rows: [0, 1], Sentence: 1 }, { Rows: [2] }, { Rows: [3] }] ||
            group.Mentions[a] is not [0] ||
            group.Pairs is not [{ Relation: "partial", Nonlocal: [var only] }, { Relation: "disjoint", Nonlocal.Length: 3 },
            { Relation: "nested", Nonlocal.Length: 1 }] || only != a ||
            CompareSites([group.Sites[0], group.Sites[0]], 0, 1, group.Mentions) is not { Relation: "equal", Nonlocal: [] })
            throw new InvalidDataException();
    }
}
