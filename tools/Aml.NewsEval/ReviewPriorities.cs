// Measure dependence on confirmed positions beside open review keys. Never assign an owner here.
internal static partial class NewsGate
{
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

        List<ReviewCoverage> report = [];
        foreach (bool proposed in new[] { false, true })
        {
            var folds = plan.Assignments.ToDictionary(a => a.Family, a => proposed ? a.ProposedFold : a.OriginalFold);
            foreach (var c in (proposed ? plan.Proposed : plan.Original).Where(c => c.UnflaggedOnly && c.CurrentStated))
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
                int exact = Pairs(equal);
                int whole = Pairs(grouped);
                if (whole > exact || exact > c.FoldPairs) throw new InvalidDataException();
                string[] critical = c.FoldPairs == 3 && exact < 3 ? support.Where(e => equal.Contains(e.Source))
                    .Select(e => e.Family).Distinct().Where(f => Pairs(equal, f) < 3).Order(StringComparer.Ordinal).ToArray() : [];
                report.Add(new(c.Type, c.Site, proposed, keys.Length, Remaining(equal), Remaining(grouped),
                    c.FoldPairs, exact, whole, critical));
            }
        }
        var priority = report.SelectMany(c => c.CriticalFamilies).ToHashSet();
        var families = docs.Where(d => batches[d.Key].Length > 0).GroupBy(d => d.Family)
            .Select(g => new ReviewFamily(g.Key, g.Select(d => d.Features.ContainsKey("quarantine")).Distinct().Single(),
                priority.Contains(g.Key), g.OrderBy(d => d.Key, StringComparer.Ordinal).SelectMany(d => batches[d.Key]).ToArray()))
            .OrderByDescending(f => f.Priority).ThenBy(f => f.Quarantine).ThenBy(f => f.Family, StringComparer.Ordinal).ToArray();
        if (families.Count(f => f.Priority && !f.Quarantine) != priority.Count) throw new InvalidDataException();
        return new(report.ToArray(), families);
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

    private static void PrioritySelfTest()
    {
        static DevelopmentRow Make(string key, string family, int fold)
        {
            DevelopmentRow row = new("dev", key, family) { Fold = fold };
            row.Add("unflagged");
            return row;
        }
        var a = Make("a", "one", 1);
        var other = Make("other", "one", 1);
        var b = Make("b", "two", 2);
        var c = Make("c", "three", 3);
        List<DevelopmentRow> docs = [a, other, b, c];
        a.Wordings.Add(new("Bail", "named", true, [(0, "x")]));
        b.Wordings.Add(new("Bail", "named", true, [(0, "y")]));
        c.Wordings.Add(new("Bail", "named", true, [(0, "z")]));
        a.Context.Add("k", new("unknown-only", "unique", "named", [1]));
        other.Context.Add("l", new("unknown-only", "unique", "unnamed", [0]));
        var groups = docs.ToDictionary(d => d.Key, _ => new List<OwnerContrast>());
        groups[a.Key].Add(new("Bail", false, "unknown", "unresolved", 1, [0, 1, 2]));
        groups[other.Key].Add(new("Search", false, "unknown-only", "unresolved", 0, [0]));
        var links = docs.ToDictionary(d => d.Key, _ => new SortedDictionary<string, LinkSummary>());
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
        // Loss in two families together need not implicate either one by itself.
        a.Wordings[0] = new("Bail", "named", true, [(0, "x")]);
        var second = Make("d", "four", 1);
        docs.Add(second);
        second.Wordings.Add(new("Bail", "named", true, [(0, "x")]));
        second.Context.Add("m", new("unknown-only", "unique", "named", [1]));
        groups[second.Key] = [new("Bail", false, "unknown", "unresolved", 1, [0, 1])];
        links[second.Key] = new() { ["m"] = new("unknown-only", "named", false, "equal", [new(1, 1, [new(0, 1, "equal")])]) };
        if (Cell(CheckPlan("equal")) is not { Pairs: 3, WithoutEqualPairs: 2, CriticalFamilies: [] })
            throw new InvalidDataException();
    }
}
