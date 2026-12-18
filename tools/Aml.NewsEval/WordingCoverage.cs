using System.Text.Json;
using Aml.Core.PublicTextReading.ProcedureEvents;

// Each key supplies only the spellings actually observed at its assigned kind of site.
// The strings stay in memory. Neither the manifest nor the console contains them.
internal static partial class NewsGate
{
    private sealed record WordingKey(string Type, string Site, bool CurrentStated, (int Row, string Form)[] Evidence)
    {
        internal string[] Forms { get; } = Evidence.Select(e => e.Form).Distinct().ToArray();
    }
    private sealed record WordingCell(string Type, string Site, bool UnflaggedOnly, bool CurrentStated,
        int Keys, int Families, int Forms, int FamilyPairs, int Folds, int FoldPairs);

    private static void RecordWording(DevelopmentRow row, Reference reference, HashSet<string> ids,
        string label, string type, List<string> names, List<string> rivals)
    {
        var locations = reference.Located(ids, label).ToArray();
        Add(false);
        if (label == type) Add(true);

        void Add(bool currentStated)
        {
            var support = locations.Where(p => !currentStated || !p.Prior).ToArray();
            if (support.Length == 0) return;
            string site = Site(support.Select(p => p.Sentence), names, rivals);
            var evidence = support.Where(p => Site([p.Sentence], names, rivals) == site)
                .Select(p => (p.Row, Form: TriggerIndex.Compact(p.Trigger))).Distinct().ToArray();
            if (evidence.Length == 0 || evidence.Any(e => e.Form.Length == 0)) throw new InvalidDataException();
            row.Wordings.Add(new(type, site, currentStated, evidence));
        }
    }

    // An augmenting path can free a form already taken by a group with another option.
    private static int DistinctPairs<T>(IEnumerable<(T Group, string Form)> edges) where T : notnull
    {
        var choices = edges.Distinct().ToLookup(e => e.Group, e => e.Form);
        var used = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var group in choices) AssignForm(group.Key, []);
        return used.Count;

        bool AssignForm(T group, HashSet<string> seen)
        {
            foreach (string form in choices[group])
            {
                if (!seen.Add(form)) continue;
                if (used.TryGetValue(form, out var other) && !AssignForm(other, seen)) continue;
                used[form] = group;
                return true;
            }
            return false;
        }
    }

    private static IEnumerable<WordingCell> WordingCells(List<DevelopmentRow> rows, Dictionary<string, int> assignment)
    {
        foreach (bool unflagged in new[] { false, true })
        {
            var keys = rows.Where(r => !unflagged || r.Features.ContainsKey("unflagged"))
                .SelectMany(r => r.Wordings.Select(k => (r.Family, Fold: assignment[r.Family], Key: k)))
                .ToLookup(x => (x.Key.Type, x.Key.Site, x.Key.CurrentStated));
            foreach (bool current in new[] { false, true })
                foreach (var type in Enum.GetValues<NewsEventType>().Where(t => t != NewsEventType.PriorRecord))
                    foreach (string site in new[] { "named", "competing", "unnamed" })
                    {
                        var cell = keys[(type.ToString(), site, current)].ToArray();
                        var edges = cell.SelectMany(x => x.Key.Forms.Select(f => (x.Family, x.Fold, Form: f))).Distinct().ToArray();
                        yield return new(type.ToString(), site, unflagged, current, cell.Length, cell.DistinctBy(x => x.Family).Count(),
                            edges.DistinctBy(e => e.Form).Count(), DistinctPairs(edges.Select(e => (e.Family, e.Form))),
                            cell.DistinctBy(x => x.Fold).Count(), DistinctPairs(edges.Select(e => (e.Fold, e.Form))));
                    }
        }
    }

    private sealed record WordingAssignment(string Family, int OriginalFold, int ProposedFold);
    private sealed record WordingPlan(WordingCell[] Original, WordingCell[] Proposed, WordingAssignment[] Assignments);
    private sealed record Bundle(string Split, int Fold, int Documents, int Profiles, int Keys, string[] Families);

    // Try one or two whole families per side. Match every main denominator exactly.
    private static IEnumerable<Bundle> Bundles(List<DevelopmentRow> rows, Dictionary<string, int> assignment)
    {
        var single = rows.GroupBy(r => r.Family).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Where(g => g.All(r => r.Features.ContainsKey("unflagged")) && g.Any(r => r.Features.ContainsKey("profiles")) &&
                g.Select(r => r.Split).Distinct().Count() == 1)
            .Select(g => new Bundle(g.First().Split, assignment[g.Key], g.Count(),
                g.Sum(r => r.Features.GetValueOrDefault("profiles")), g.Sum(r => r.Features.GetValueOrDefault("keys")), [g.Key]))
            .ToList();
        foreach (var a in single) yield return a;
        for (int i = 0; i < single.Count; i++)
            for (int j = i + 1; j < single.Count; j++)
            {
                var a = single[i];
                var b = single[j];
                if (a.Fold == b.Fold && a.Split == b.Split)
                    yield return new(a.Split, a.Fold, a.Documents + b.Documents, a.Profiles + b.Profiles,
                        a.Keys + b.Keys, [a.Families[0], b.Families[0]]);
            }
    }

    private static WordingPlan PlanWordings(List<DevelopmentRow> rows)
    {
        var original = rows.GroupBy(r => r.Family).OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(r => r.Fold).Distinct().Single());
        var assignment = original;
        var before = WordingCells(rows, original).ToArray();
        var current = before;
        var splitCells = rows.SelectMany(r => r.Features.Keys
                .Where(k => k.StartsWith("cell.", StringComparison.Ordinal) || k.StartsWith("unflagged-cell.", StringComparison.Ordinal))
                .Select(k => (r.Split, Cell: k, r.Family)))
            .GroupBy(x => (x.Split, x.Cell)).Select(g => g.Select(x => x.Family).Distinct().ToArray()).ToArray();
        while (Improve()) { }
        return new(before, current, original.Keys.Order(StringComparer.Ordinal)
            .Select(f => new WordingAssignment(f, original[f], assignment[f])).ToArray());

        bool Improve()
        {
            foreach (var group in Bundles(rows, assignment).GroupBy(b => (b.Split, b.Documents, b.Profiles, b.Keys, b.Families.Length)))
                foreach (var left in group)
                    foreach (var right in group.Where(b => b.Fold > left.Fold))
                    {
                        var next = new Dictionary<string, int>(assignment);
                        foreach (var f in left.Families) next[f] = right.Fold;
                        foreach (var f in right.Families) next[f] = left.Fold;
                        if (splitCells.Any(fs => fs.DistinctBy(f => next[f]).Count() < fs.DistinctBy(f => assignment[f]).Count()))
                            continue;
                        var proposed = WordingCells(rows, next).ToArray();
                        if (current.Zip(proposed).Any(p => p.Second.FoldPairs < p.First.FoldPairs || p.Second.Folds < p.First.Folds))
                            continue;
                        if (!current.Zip(proposed).Any(p => p.First.UnflaggedOnly && p.First.CurrentStated &&
                            p.First.FoldPairs < 3 && p.Second.FoldPairs == 3)) continue;
                        assignment = next;
                        current = proposed;
                        return true;
                    }
            return false;
        }
    }

    private static void WordingSelfTest()
    {
        if (DistinctPairs<int>([(1, "a"), (1, "b"), (2, "a"), (2, "a")]) != 2 ||
            DistinctPairs<int>([(1, "a"), (1, "b"), (1, "c"), (2, "a"), (3, "a")]) != 2)
            throw new InvalidDataException();
        var doc = new Doc("test", false, "aa xx。aa bb yy。zz。oo。", [], [
            new("a", "PER-Suspect", ["aa"]), new("b", "PER-Suspect", ["bb"])], []);
        using var fixture = JsonDocument.Parse("""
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
            """);
        var row = Describe("dev", doc, new Reference(fixture.RootElement, new TriggerIndex(doc.Text)), _ => "f", wording: true);
        if (row.Wordings.Count != 3 ||
            row.Wordings.Single(k => k.CurrentStated) is not { Type: "Arrest", Site: "named", Forms: ["xx"] } ||
            row.Wordings.Single(k => !k.CurrentStated && k.Type == "Arrest") is not { Site: "competing", Forms: ["yy"] } ||
            row.Wordings.Single(k => k.Type == "Bail") is not { Site: "unnamed", Forms: ["xx"] })
            throw new InvalidDataException();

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

        // A single swap would disturb the key counts. The two balanced pairs can trade.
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
