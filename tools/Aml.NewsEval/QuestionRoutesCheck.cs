using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Question = Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions.Question;

internal static partial class NewsGate
{
    private static void RouteSelfTest()
    {
        CheckRouteAdmissions();
        CheckRouteBatches();
        CheckRouteCells();
    }

    private static void CheckRouteAdmissions()
    {
        Question whole = new(0, "aa", "xx", true, false);
        var limited = whole with { CaseOnly = true };
        if (Admission(whole, "Arrest", new(false, false, 5, false)) != Route.Conditional ||
            Admission(whole, "Arrest", new(false, true, 5, false)) != Route.Listed ||
            Admission(whole, "Arrest", new(false, true, 6, false)) != Route.Filtered ||
            Admission(limited, "Arrest", new(false, false, 0, false)) != Route.Filtered ||
            Admission(limited, "Referral", new(false, false, 0, false)) != Route.Conditional ||
            Admission(whole with { Whole = false }, "Arrest", new(true, true, 0, false)) != Route.Filtered)
            throw new InvalidDataException();
        var isolated = new ProseBatch(["xx。"], [new("aa", ["aa"], "PER-Suspect", 1)], 1);
        if (isolated.PathFor("xx。", "Search") != Route.NoAnchor) throw new InvalidDataException();
        string[] names = ["aa", "bb", "cc", "dd", "ee", "ff"];
        var crowded = new ProseBatch(["xx。", "bb。", "aa。"],
            names.Select(n => new TaggedEntity(n, [n], "PER-Suspect", 1)).ToList(), 1);
        if (!crowded.Inspect("bb。", "Arrest").Limits.SequenceEqual(["case-only", "many"])) throw new InvalidDataException();
    }

    private static void CheckRouteBatches()
    {
        var restricted = FirstBatch("aa。bb。", ["aa"], new("test", ["PER-Suspect"], [[0, 2, 0], [3, 2, 0]]), out _);
        var (path, limits, _) = restricted.Inspect("bb。", "Arrest");
        if (path != Route.Filtered || !limits.SequenceEqual(["case-only"]) ||
            restricted.PathFor("bb。", "Referral") != Route.Conditional) throw new InvalidDataException();
        var batch = FirstBatch("aa。xx。", ["aa"], new("test", ["PER-Other"], [[0, 2, 0]]), out int targets);
        if (targets != 1 || batch.PathFor("aa。", "Search") != Route.Named ||
            batch.Probe()?.PathFor("xx。", "Search") != Route.Carried ||
            batch.PathFor("xx。", "Search") != Route.Absent) throw new InvalidDataException();
        var other = FirstBatch("aa。bb。xx。", ["aa"], new("test", ["PER-Suspect"], [[0, 2, 0], [3, 2, 0]]), out _);
        if (other.PathFor("xx。", "Search") != Route.Conditional || other.Probe() is not null) throw new InvalidDataException();
        var conditional = other.Inspect("xx。", "Search").Conditional;
        if (other.AnchorEvidence(conditional, [("bb。", "Search", true)]) != "none" ||
            other.AnchorEvidence(conditional, [("aa。", "Search", false)]) != "other" ||
            other.AnchorEvidence(conditional, [("aa。", "Search", false), ("aa。", "Arrest", true)]) != "current")
            throw new InvalidDataException();
    }

    private static void CheckRouteCells()
    {
        var rows = Enumerable.Range(1, 3).Select(i => new DevelopmentRow("dev", $"d{i}", $"f{i}") { Fold = i }).ToList();
        rows.ForEach(r => r.Add("unflagged"));
        var routes = rows.ToDictionary(r => r.Key, r => new RouteKey[] {
            new(r.Key, "Arrest", "named", 1, [new(0, "named", r.Fold == 3 ? "Conditional" : "Named", null, [], r.Key, r.Fold == 3 ? "other" : null),
                new(1, "unnamed", "Named", null, [], "other"), new(2, "named", "Named", null, [], "d1")]) });
        var cells = RouteCells(rows, routes).Where(c => c.Keys > 0).ToList();
        if (cells.Count != 4 || !cells.Select(c => c.Pairs).SequenceEqual([3, 3, 3, 2]) ||
            cells.Any(c => c.Keys != 3 || c.Site != "named")) throw new InvalidDataException();
    }
}
