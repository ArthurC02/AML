internal static partial class NewsGate
{
    private static readonly bool[] ProposedModes = [false, true];

    private sealed record ReviewBatch(string Document, string Type, int[] Rows, string[] Keys);
    private sealed record ReviewFamily(string Family, bool Quarantine, bool Priority, ReviewBatch[] Batches);
    private sealed record ReviewCoverage(string Type, string Site, bool Proposed, int Keys, int WithoutEqualKeys,
        int WithoutGroupKeys, int Pairs, int WithoutEqualPairs, int WithoutGroupPairs, string[] CriticalFamilies);
    private sealed record PriorityPlan(ReviewCoverage[] Coverage, ReviewFamily[] Families);

    private static IEnumerable<ReviewBatch> Batches(DevelopmentRow doc, List<OwnerContrast> groups)
    {
        var byRow = groups.SelectMany(g => g.Rows.Select(i => (i, g))).ToDictionary(x => x.i, x => x.g);
        foreach (var batch in doc.Context.GroupBy(k => k.Value.Rows.Select(i => byRow[i]).Distinct().Single())
                     .OrderBy(b => b.Key.Rows[0]))
            yield return new(doc.Key, batch.Key.Type, batch.Key.Rows, batch.Select(k => k.Key).ToArray());
    }

    private static PriorityPlan Priorities(List<DevelopmentRow> docs, WordingPlan plan,
        Dictionary<string, List<OwnerContrast>> groups, Dictionary<string, SortedDictionary<string, LinkSummary>> links)
    {
        var batches = docs.ToDictionary(d => d.Key, d => Batches(d, groups[d.Key]).ToArray());
        var grouped = batches.SelectMany(b => b.Value.SelectMany(g => g.Rows.Select(i => (b.Key, i)))).ToHashSet();
        var equal = links.SelectMany(d => d.Value.Values.SelectMany(v => v.Links).SelectMany(l => l.Peers)
            .Where(p => p.Relation == "equal").Select(p => (d.Key, p.Row))).ToHashSet();
        if (!equal.IsSubsetOf(grouped)) throw new InvalidDataException();
        var cells = docs.Where(d => d.Features.ContainsKey("unflagged"))
            .SelectMany(d => d.Wordings.Where(k => k.CurrentStated).Select(k => (d.Family, d.Key, Wording: k)))
            .ToLookup(x => (x.Wording.Type, x.Wording.Site));
        var evaluator = new PriorityEvaluator(plan, cells, equal, grouped);
        var report = ProposedModes.SelectMany(evaluator.CoverageFor).ToArray();
        var priority = report.SelectMany(c => c.CriticalFamilies).ToHashSet();
        var families = docs.Where(d => batches[d.Key].Length > 0).GroupBy(d => d.Family)
            .Select(g => new ReviewFamily(g.Key, g.Select(d => d.Features.ContainsKey("quarantine")).Distinct().Single(),
                priority.Contains(g.Key), g.OrderBy(d => d.Key, StringComparer.Ordinal).SelectMany(d => batches[d.Key]).ToArray()))
            .OrderByDescending(f => f.Priority).ThenBy(f => f.Quarantine).ThenBy(f => f.Family, StringComparer.Ordinal).ToArray();
        if (families.Count(f => f.Priority && !f.Quarantine) != priority.Count) throw new InvalidDataException();
        return new(report, families);
    }

    private sealed class PriorityEvaluator(WordingPlan plan,
        ILookup<(string Type, string Site), (string Family, string Key, WordingKey Wording)> cells,
        HashSet<(string, int)> equal, HashSet<(string, int)> grouped)
    {
        internal IEnumerable<ReviewCoverage> CoverageFor(bool proposed)
        {
            var folds = plan.Assignments.ToDictionary(a => a.Family, a => proposed ? a.ProposedFold : a.OriginalFold);
            return (proposed ? plan.Proposed : plan.Original).Where(c => c.UnflaggedOnly && c.CurrentStated)
                .Select(c => MeasureCell(c, folds, proposed));
        }

        private ReviewCoverage MeasureCell(WordingCell c, Dictionary<string, int> folds, bool proposed)
        {
            var keys = cells[(c.Type, c.Site)].ToArray();
            var support = keys.SelectMany(k => k.Wording.Evidence.Select(e =>
                (k.Family, Fold: folds[k.Family], e.Form, Source: (k.Key, e.Row)))).ToArray();
            int Pairs(HashSet<(string, int)> omit, string? family = null) => DistinctPairs(support
                .Where(e => (family != null && e.Family != family) || !omit.Contains(e.Source))
                .Select(e => (e.Fold, e.Form)));
            int Remaining(HashSet<(string, int)> omit) =>
                keys.Count(k => k.Wording.Evidence.Any(e => !omit.Contains((k.Key, e.Row))));
            if (keys.Length != c.Keys || Pairs([]) != c.FoldPairs) throw new InvalidDataException();
            int exact = Pairs(equal), whole = Pairs(grouped);
            if (whole > exact || exact > c.FoldPairs) throw new InvalidDataException();
            string[] critical = c.FoldPairs == 3 && exact < 3 ? support.Where(e => equal.Contains(e.Source))
                .Select(e => e.Family).Distinct().Where(f => Pairs(equal, f) < 3).Order(StringComparer.Ordinal).ToArray() : [];
            return new(c.Type, c.Site, proposed, keys.Length, Remaining(equal), Remaining(grouped), c.FoldPairs, exact, whole, critical);
        }
    }

    private static void ReportPriorities(PriorityPlan plan)
    {
        Console.WriteLine("proposed type site keys without-equal without-group pairs without-equal without-group critical-families");
        foreach (var c in plan.Coverage)
            Console.WriteLine($"{c.Proposed} {c.Type} {c.Site} {c.Keys} {c.WithoutEqualKeys} {c.WithoutGroupKeys} " +
                $"{c.Pairs} {c.WithoutEqualPairs} {c.WithoutGroupPairs} {c.CriticalFamilies.Length}");
        Console.WriteLine("priority quarantine families batches keys rows");
        foreach (var g in plan.Families.GroupBy(f => (f.Priority, f.Quarantine)))
        {
            var batches = g.SelectMany(f => f.Batches).ToArray();
            Console.WriteLine($"{g.Key.Priority} {g.Key.Quarantine} {g.Count()} {batches.Length} " +
                $"{batches.Sum(b => b.Keys.Length)} {batches.Sum(b => b.Rows.Length)}");
        }
    }

    private static DevelopmentRow MakePriorityRow(string key, string family, int fold)
    {
        DevelopmentRow row = new("dev", key, family) { Fold = fold };
        row.Add("unflagged");
        return row;
    }

    private static void PrioritySelfTest()
    {
        var a = MakePriorityRow("a", "one", 1);
        var other = MakePriorityRow("other", "one", 1);
        List<DevelopmentRow> docs = [a, other, MakePriorityRow("b", "two", 2), MakePriorityRow("c", "three", 3)];
        a.Wordings.Add(new("Bail", "named", true, [(0, "x")]));
        docs[2].Wordings.Add(new("Bail", "named", true, [(0, "y")]));
        docs[3].Wordings.Add(new("Bail", "named", true, [(0, "z")]));
        a.Context.Add("k", new("unknown-only", "unique", "named", [1]));
        other.Context.Add("l", new("unknown-only", "unique", "unnamed", [0]));
        var groups = docs.ToDictionary(d => d.Key, _ => new List<OwnerContrast>());
        groups[a.Key].Add(new("Bail", false, "unknown", "unresolved", 1, [0, 1, 2]));
        groups[other.Key].Add(new("Search", false, "unknown-only", "unresolved", 0, [0]));
        var links = docs.ToDictionary(d => d.Key, _ => new SortedDictionary<string, LinkSummary>());
        CheckPriorityPlans(docs, a, groups, links);
    }

    private static void CheckPriorityPlans(List<DevelopmentRow> docs, DevelopmentRow a,
        Dictionary<string, List<OwnerContrast>> groups, Dictionary<string, SortedDictionary<string, LinkSummary>> links)
    {
        PriorityPlan CheckPlan(string relation)
        {
            links[a.Key]["k"] = new("unknown-only", "named", false, relation, [new(1, 1, [new(0, 1, relation)])]);
            return Priorities(docs, PlanWordings(docs), groups, links);
        }
        static ReviewCoverage Cell(PriorityPlan p) => p.Coverage.Single(x => !x.Proposed && x.Keys > 0);
        var exact = CheckPlan("equal");
        if (Cell(exact) is not { Pairs: 3, WithoutEqualPairs: 2, WithoutGroupPairs: 2, CriticalFamilies: ["one"] } ||
            exact.Families is not [{ Priority: true, Batches: [{ Keys: ["k"] }, { Keys: ["l"] }] }] ||
            Cell(CheckPlan("overlap")) is not { WithoutEqualPairs: 3, WithoutGroupPairs: 2, CriticalFamilies: [] })
            throw new InvalidDataException();
        a.Wordings[0] = new("Bail", "named", true, [(0, "x"), (2, "x")]);
        if (Cell(CheckPlan("equal")) is not { WithoutEqualKeys: 3, WithoutGroupKeys: 2, WithoutEqualPairs: 3 })
            throw new InvalidDataException();
        CheckSharedFamilyLoss(docs, a, groups, links);
    }

    private static void CheckSharedFamilyLoss(List<DevelopmentRow> docs, DevelopmentRow a,
        Dictionary<string, List<OwnerContrast>> groups, Dictionary<string, SortedDictionary<string, LinkSummary>> links)
    {
        a.Wordings[0] = new("Bail", "named", true, [(0, "x")]);
        var second = MakePriorityRow("d", "four", 1);
        docs.Add(second);
        second.Wordings.Add(new("Bail", "named", true, [(0, "x")]));
        second.Context.Add("m", new("unknown-only", "unique", "named", [1]));
        groups[second.Key] = [new("Bail", false, "unknown", "unresolved", 1, [0, 1])];
        links[second.Key] = new() { ["m"] = new("unknown-only", "named", false, "equal", [new(1, 1, [new(0, 1, "equal")])]) };
        links[a.Key]["k"] = new("unknown-only", "named", false, "equal", [new(1, 1, [new(0, 1, "equal")])]);
        var plan = Priorities(docs, PlanWordings(docs), groups, links);
        if (plan.Coverage.Single(x => !x.Proposed && x.Keys > 0) is not { Pairs: 3, WithoutEqualPairs: 2, CriticalFamilies: [] })
            throw new InvalidDataException();
    }
}
