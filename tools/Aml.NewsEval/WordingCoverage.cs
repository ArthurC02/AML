using System.Text.Json;
using Aml.Core.PublicTextReading.ProcedureEvents;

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

    private static WordingPlan PlanWordings(List<DevelopmentRow> rows) => new WordingPlanner(rows).Run();

    private sealed class WordingPlanner
    {
        private readonly List<DevelopmentRow> rows;
        private readonly Dictionary<string, int> original;
        private readonly WordingCell[] before;
        private readonly string[][] splitCells;
        private Dictionary<string, int> assignment;
        private WordingCell[] current;

        internal WordingPlanner(List<DevelopmentRow> rows)
        {
            this.rows = rows;
            original = rows.GroupBy(r => r.Family).OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(r => r.Fold).Distinct().Single());
            assignment = original;
            before = WordingCells(rows, original).ToArray();
            current = before;
            splitCells = rows.SelectMany(r => r.Features.Keys
                    .Where(k => k.StartsWith("cell.", StringComparison.Ordinal) || k.StartsWith("unflagged-cell.", StringComparison.Ordinal))
                    .Select(k => (r.Split, Cell: k, r.Family)))
                .GroupBy(x => (x.Split, x.Cell)).Select(g => g.Select(x => x.Family).Distinct().ToArray()).ToArray();
        }

        internal WordingPlan Run()
        {
            while (TryImprove()) { }
            return new(before, current, original.Keys.Order(StringComparer.Ordinal)
                .Select(f => new WordingAssignment(f, original[f], assignment[f])).ToArray());
        }

        private bool TryImprove()
        {
            foreach (var group in Bundles(rows, assignment).GroupBy(b => (b.Split, b.Documents, b.Profiles, b.Keys, b.Families.Length)))
                foreach (var (left, right) in group.SelectMany(l => group.Where(r => r.Fold > l.Fold).Select(r => (l, r))))
                    if (TrySwapBundles(left, right)) return true;
            return false;
        }

        private bool TrySwapBundles(Bundle left, Bundle right)
        {
            var next = new Dictionary<string, int>(assignment);
            foreach (var f in left.Families) next[f] = right.Fold;
            foreach (var f in right.Families) next[f] = left.Fold;
            if (splitCells.Any(fs => fs.DistinctBy(f => next[f]).Count() < fs.DistinctBy(f => assignment[f]).Count()))
                return false;
            var proposed = WordingCells(rows, next).ToArray();
            if (current.Zip(proposed).Any(p => p.Second.FoldPairs < p.First.FoldPairs || p.Second.Folds < p.First.Folds))
                return false;
            if (!current.Zip(proposed).Any(p => p.First.UnflaggedOnly && p.First.CurrentStated &&
                p.First.FoldPairs < 3 && p.Second.FoldPairs == 3))
                return false;
            assignment = next;
            current = proposed;
            return true;
        }
    }
}
