using System.Text.Json;

internal static partial class NewsGate
{
    private static void DiversitySelfTest()
    {
        ContrastSelfTest();
        LinkSelfTest();
        WordingSelfTest();
        GapSelfTest();
        PrioritySelfTest();
        OverlapSelfTest();
        RouteSelfTest();
        SentenceSelfTest();
        RosterSelfTest();
        BoundarySelfTest();
        CheckPlacement();
        CheckSites();
        var doc = new Doc("sample", "aa one。bb two。", [], [new("a", "PER-Suspect", ["aa"])], []);
        CheckSample(doc);
        CheckContexts(doc);
        CheckFolds();
    }
    private static void CheckPlacement()
    {
        var repeated = new TriggerIndex("aa Ｘxx。bb y。bb y。");
        if (repeated.Locate("aa Xxx", "x") is not null ||
            repeated.Review("aa Xxx", "x") != ("repeated-cue", "aa Ｘxx。") ||
            repeated.Review("x", "x") != ("repeated-phrase", "aa Ｘxx。") ||
            repeated.Review("bb y", "y") != ("cross-boundary", null) ||
            repeated.Review("x。bb y", "y") != ("duplicate-line", null) ||
            repeated.Review("x。bb", "x。b") != ("cross-boundary", null) ||
            repeated.Review("aa", "z") != ("missing", null) ||
            repeated.Review("aa", "") != ("missing", null) ||
            new TriggerIndex("aaa").Review("aaa", "aa") != ("repeated-cue", "aaa") ||
            repeated.Review("aa", "aa") != ("unique", "aa Ｘxx。")) throw new InvalidDataException();
    }
    private static void CheckSites()
    {
        string Classify(params string[] sites) => Site(sites, ["aa"], ["bb"]);
        if (Classify() != "unlocated" || Classify("bb") != "unnamed" || Classify("aa") != "named" ||
            Classify("aa", "aa bb") != "competing") throw new InvalidDataException();
        if (!AdjacentName(["aa", "bb"], "bb", ["aa"]) || !AdjacentName(["bb", "aa"], "bb", ["aa"]) ||
            AdjacentName(["aa", "cc", "bb"], "bb", ["aa"])) throw new InvalidDataException();
        if (!new Signature("abcdefghijklmnopqrstuvwxy").Related(new("abcdefghijklmnopqrstuvwxy678")) ||
            new Signature("abcdefghijklmnopqrstuvwx").Related(new("abcdefghijklmnopqrstuvwx678")))
            throw new InvalidDataException();
    }
    private static void CheckSample(Doc doc)
    {
        using var fixture = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"two"},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"two"},
                {"type":"Bail","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"absent","trigger":"absent","prior":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"undetermined":true}
              ]
            }
            """);
        var sample = Describe("dev", doc, new Reference(fixture.RootElement, new TriggerIndex(doc.Text), review: true),
            _ => "x");
        if (!sample.Context.Keys.SequenceEqual(sample.Review.Keys) || sample.Context.Values.Any(v => v.Site != "unlocated") ||
            sample.Context.Values.Single(v => v.Reason == "unknown-only").Rows is not [3] ||
            sample.Context.Values.Single(v => v.Reason == "unlocated").Rows is not [2]) throw new InvalidDataException();
        if (sample.Features["keys"] != 3 || sample.Features["prior-marker"] != 1 || sample.Features["unknown-only"] != 1 ||
            sample.Features["cell.Arrest.unnamed"] != 1 || sample.Features["unnamed.adjacent"] != 1 ||
            sample.Features["cell.Bail.unlocated"] != 1 || sample.Review.Count != 2) throw new InvalidDataException();
    }
    private static void CheckContexts(Doc doc)
    {
        using var contexts = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa one","trigger":"a"},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"bb two","trigger":"b","undetermined":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa one","trigger":"one","undetermined":true,"prior":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"absent","trigger":"z","undetermined":true}
              ]
            }
            """);
        var reviewed = Describe("dev", doc, new Reference(contexts.RootElement, new TriggerIndex(doc.Text), review: true),
            _ => "x");
        if (reviewed.Features["cell.Arrest.unlocated"] != 1 || reviewed.Context.Count != 3 ||
            reviewed.Context.Values.Single(v => v.Reason == "unlocated") is not { Site: "named", Placement: "repeated-cue", Rows: [0] } ||
            reviewed.Context.Values.Single(v => v.Placement == "mixed") is not { Site: "unlocated", Rows: [2, 3] } ||
            reviewed.Context.Values.Single(v => v.Placement == "unique") is not { Site: "named", Rows: [2] })
            throw new InvalidDataException();
    }
    private static void CheckFolds()
    {
        List<DevelopmentRow> rows = [new("dev", "a", "x"), new("dev", "b", "x"), new("dev2", "c", "y"),
            new("dev", "d", "d"), new("dev", "e", "e")];
        foreach (var r in rows) r.Add("documents");
        var matches = JoinFamilies(rows, [new("one"), new("two"), new("two!"), new("four"), new("five")]);
        rows[0].Add("cell.Arrest.named");
        rows[3].Add("cell.Arrest.named");
        Quarantine(rows, [0, 0, 3, 0, 0]);
        if (rows.Count(r => r.Features.ContainsKey("quarantine")) != 3 ||
            rows[0].Features.ContainsKey("unflagged-cell.Arrest.named") ||
            rows[3].Features["unflagged-cell.Arrest.named"] != 1) throw new InvalidDataException();
        Assign(rows);
        var before = rows.Select(r => r.Fold).ToArray();
        rows.Reverse();
        Assign(rows);
        rows.Reverse();
        if (matches != (1, 0, 1) || rows.Take(3).Select(r => r.Fold).Distinct().Count() != 1 ||
            rows.Select(r => r.Fold).Distinct().Count() != 3 || !before.SequenceEqual(rows.Select(r => r.Fold)))
            throw new InvalidDataException();
    }
}
