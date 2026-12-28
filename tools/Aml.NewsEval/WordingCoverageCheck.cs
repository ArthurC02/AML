using System.Text.Json;

internal static partial class NewsGate
{
    private const string WordingFixture = """
        {
          "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Suspect"}],
          "events":[
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa xx","trigger":"ｘｘ"},
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa bb yy","trigger":"yy","prior":true},
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"zz","trigger":"zz"},
            {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"oo","trigger":"oo","undetermined":true},
            {"type":"Bail","certainty":"Requested","persons":["b"],"orgs":[],"sentence":"aa xx","trigger":"xx"},
            {"type":"Search","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"aa xx","trigger":"x"}
          ]
        }
        """;

    private static void WordingSelfTest()
    {
        CheckWordingDocument();
        CheckWordingCells();
        CheckWordingSwap();
    }

    private static void CheckWordingDocument()
    {
        if (DistinctPairs<int>([(1, "a"), (1, "b"), (2, "a"), (2, "a")]) != 2 ||
            DistinctPairs<int>([(1, "a"), (1, "b"), (1, "c"), (2, "a"), (3, "a")]) != 2)
            throw new InvalidDataException();
        var doc = new Doc("test", "aa xx。aa bb yy。zz。oo。", [], [
            new("a", "PER-Suspect", ["aa"]), new("b", "PER-Suspect", ["bb"])], []);
        using var fixture = JsonDocument.Parse(WordingFixture);
        var row = Describe("dev", doc, new Reference(fixture.RootElement, new TriggerIndex(doc.Text)), _ => "f", wording: true);
        if (row.Wordings.Count != 3 ||
            row.Wordings.Single(k => k.CurrentStated) is not { Type: "Arrest", Site: "named", Forms: ["xx"] } ||
            row.Wordings.Single(k => !k.CurrentStated && k.Type == "Arrest") is not { Site: "competing", Forms: ["yy"] } ||
            row.Wordings.Single(k => k.Type == "Bail") is not { Site: "unnamed", Forms: ["xx"] })
            throw new InvalidDataException();
    }

    private static void CheckWordingCells()
    {
        var sample = new List<DevelopmentRow>();
        foreach (var (family, fold, form) in new[] { ("a", 1, "x"), ("a", 1, "y"), ("b", 2, "z"), ("c", 3, "z"), ("d", 3, "w") })
        {
            var r = new DevelopmentRow("dev", family + form, family) { Fold = fold };
            if (family != "d") r.Add("unflagged");
            r.Wordings.Add(new("Arrest", "named", true, [(0, form)]));
            sample.Add(r);
        }
        var cells = PlanWordings(sample).Original.Where(c => c.Keys > 0).ToArray();
        if (cells is not [{ Keys: 5, Families: 4, Forms: 4, FamilyPairs: 3, Folds: 3, FoldPairs: 3 },
            { UnflaggedOnly: true, Keys: 4, Families: 3, Forms: 3, FamilyPairs: 2, Folds: 3, FoldPairs: 2 }])
            throw new InvalidDataException();
    }

    private static void CheckWordingSwap()
    {
        var pairs = new List<DevelopmentRow>();
        foreach (var (family, fold, count, form) in new[] { ("a", 1, 1, "x"), ("b", 1, 4, ""), ("f", 1, 12, "y"),
                     ("c", 2, 2, ""), ("d", 2, 3, ""), ("e", 3, 9, "z") })
        {
            var r = new DevelopmentRow("dev", family, family) { Fold = fold };
            r.Add("profiles");
            r.Add("keys", count);
            r.Add("unflagged");
            if (form != "") r.Wordings.Add(new("Arrest", "named", true, [(0, form)]));
            pairs.Add(r);
        }
        var plan = PlanWordings(pairs);
        if (plan.Assignments.Count(x => x.OriginalFold != x.ProposedFold) != 4 ||
            plan.Original.Single(x => x.CurrentStated && x.UnflaggedOnly && x.Keys > 0).FoldPairs != 2 ||
            plan.Proposed.Single(x => x.CurrentStated && x.UnflaggedOnly && x.Keys > 0).FoldPairs != 3 ||
            pairs[0].Fold != 1) throw new InvalidDataException();
        pairs[0].Features.Remove("unflagged");
        if (PlanWordings(pairs).Assignments.Any(x => x.OriginalFold != x.ProposedFold)) throw new InvalidDataException();
    }
}
