using System.Text.Json;

internal static partial class NewsGate
{
    private static TriggerIndex.Placement[] Alternatives(JsonElement root, int row, TriggerIndex index)
    {
        var e = root.GetProperty("events")[row];
        return index.Placements(e.GetProperty("sentence").GetString()!, e.GetProperty("trigger").GetString()!);
    }

    // Only for keys with no located row. Review has already checked the sentence
    // occurs once. Keep every possible occurrence, including overlapping ones.
    private static List<(string Sentence, string Trigger, bool Prior, int Row)> SentenceRows(
        Reference reference, HashSet<string> ids, string label, JsonElement root, TriggerIndex index)
    {
        List<(string, string, bool, int)> result = [];
        foreach (var s in reference.ReviewSites.Where(s => !s.Unknown && ids.Contains(s.Fact.Id) && s.Fact.Label == label)
            .DistinctBy(s => s.Row).OrderBy(s => s.Row))
        {
            var e = root.GetProperty("events")[s.Row];
            if (e.TryGetProperty("prior", out var prior) && prior.GetBoolean()) continue;
            if (s.Kind != "repeated-cue" || s.Line is null) return [];
            var choices = Alternatives(root, s.Row, index);
            if (choices.Length < 2 || choices[0].Sentence < 0 || choices.Any(c => c.Sentence != choices[0].Sentence))
                return [];
            result.Add((s.Line, e.GetProperty("trigger").GetString()!, false, s.Row));
        }
        return result;
    }

    private static void SentenceSelfTest()
    {
        var doc = new Doc("sample", false, "aa xxx。yy。yy。", [], [new("a", "PER-Suspect", ["aa"])], []);
        var tags = new TagCache(doc.Name, ["PER-Suspect"], [[0, 2, 0]]);
        using var gold = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx"},
                {"type":"Search","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"aa"},
                {"type":"Search","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx"},
                {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx","prior":true},
                {"type":"Referral","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx","undetermined":true},
                {"type":"Questioning","certainty":"Reported","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx"},
                {"type":"Indictment","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xxx","trigger":"xx"},
                {"type":"Indictment","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"yy。yy","trigger":"yy"}
              ]
            }
            """);
        var index = new TriggerIndex(doc.Text);
        var reference = new Reference(gold.RootElement, index, review: true);
        var expanded = QuestionRoutes(doc, "key", reference, tags, gold.RootElement);
        if (expanded.Length != 2 ||
            expanded.Single(k => k.Type == "Arrest").Evidence is not [{ Row: 0, Placements: [{ Start: 2, End: 4, Sentence: 0 }, { Start: 3, End: 5, Sentence: 0 }] }] ||
            expanded.Single(k => k.Type == "Search").Evidence is not [{ Row: 1, Placements: [{ Start: 0, End: 2, Sentence: 0 }] }] ||
            QuestionRoutes(doc, "key", reference, tags) is not [{ Type: "Search", Evidence: [{ Row: 1, Placements: null }] }] ||
            index.Locate("aa xxx", "xx") is not null) throw new InvalidDataException();
    }
}
