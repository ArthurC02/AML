internal static partial class NewsGate
{
    private sealed class FamilyLoad(IGrouping<string, DevelopmentRow> group)
    {
        internal readonly IGrouping<string, DevelopmentRow> Rows = group;
        internal readonly (string Name, int Value)[] Loads = group.SelectMany(r => r.Features.Select(f => (Name: r.Split + "." + f.Key, f.Value)))
            .GroupBy(f => f.Name).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (Name: x.Key, Value: x.Sum(f => f.Value))).ToArray();
        internal int Index => Rows.First().Fold - 1;
        internal void Place(int index)
        {
            foreach (var row in Rows) row.Fold = index + 1;
        }
    }
    private static void Assign(List<DevelopmentRow> rows)
    {
        foreach (var row in rows) row.Fold = 0;
        var groups = rows.GroupBy(r => r.Family).Select(g => new FamilyLoad(g)).ToList();
        var planner = new Folds(groups);
        planner.Balance();
    }
    private sealed class Folds
    {
        private readonly Dictionary<string, (int Total, int Families)> totals;
        private readonly Dictionary<string, int>[] folds = [new(), new(), new()];
        private readonly List<FamilyLoad> ordered;
        internal Folds(List<FamilyLoad> groups)
        {
            totals = groups.SelectMany(g => g.Loads).GroupBy(f => f.Name)
                .ToDictionary(g => g.Key, g => (Total: g.Sum(f => f.Value), Families: g.Count()));
            ordered = groups.OrderByDescending(g => g.Loads.Count(f => totals[f.Name].Families == 3))
                .ThenByDescending(g => g.Loads.Sum(f => (double)f.Value / totals[f.Name].Total))
                .ThenBy(g => g.Rows.Key, StringComparer.Ordinal).ToList();
        }
        private double Cost(string name, int count)
        {
            var (total, families) = totals[name];
            var feature = name.Split('.')[1];
            if (count == 0 && families >= 3) return feature is "cell" or "unflagged-cell" ? 50 : 5;
            var weight = feature is "documents" or "profiles" or "keys" or "unflagged-keys" ? 40 : 1;
            return weight * Math.Pow((double)count / total, 2);
        }
        internal void Balance()
        {
            var pairs = ordered.SelectMany((a, i) => ordered.Skip(i + 1).Select(b => (a, b)));
            while (MoveAll() || pairs.Any(pair => Swap(pair.a, pair.b))) { }
        }
        private bool MoveAll()
        {
            bool moved = false;
            foreach (var group in ordered) moved |= Move(group);
            return moved;
        }
        private bool Move(FamilyLoad g)
        {
            var old = g.Index;
            double Delta(int i, int direction) => g.Loads.Sum(f =>
            {
                int n = folds[i].GetValueOrDefault(f.Name);
                return Cost(f.Name, n + direction * f.Value) - Cost(f.Name, n);
            });
            int next = Enumerable.Range(0, 3).Where(i => i != old).MinBy(i => Delta(i, 1));
            if (old >= 0 && Delta(old, -1) + Delta(next, 1) >= -1e-10) return false;
            if (old >= 0) Update(g, old, -1);
            Update(g, next, 1);
            g.Place(next);
            return true;
        }
        private void Update(FamilyLoad group, int index, int sign)
        {
            foreach (var f in group.Loads) folds[index][f.Name] = folds[index].GetValueOrDefault(f.Name) + sign * f.Value;
        }
        private bool Swap(FamilyLoad a, FamilyLoad b)
        {
            int left = a.Index, right = b.Index;
            if (left == right) return false;
            var change = a.Loads.ToDictionary(f => f.Name, f => -f.Value);
            foreach (var f in b.Loads) change[f.Name] = change.GetValueOrDefault(f.Name) + f.Value;
            double delta = 0;
            foreach (var (name, amount) in change)
            {
                var x = folds[left].GetValueOrDefault(name);
                var y = folds[right].GetValueOrDefault(name);
                delta += Cost(name, x + amount) - Cost(name, x) + Cost(name, y - amount) - Cost(name, y);
            }
            if (delta >= -1e-10) return false;
            Update(a, left, -1);
            Update(a, right, 1);
            Update(b, right, -1);
            Update(b, left, 1);
            a.Place(right);
            b.Place(left);
            return true;
        }
    }
}
