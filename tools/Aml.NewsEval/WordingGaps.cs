internal static partial class NewsGate
{
    private sealed record Support(string Family, int Fold, string Form);
    private sealed record Gap(string Type, string Site, bool Proposed, int Families, int FoldPairs,
        int WorstPairs, int ReducingFamilies, int[] ReuseFolds, int[][] Complete, int[][] Resilient);

    private static Gap MeasureGap(string type, string site, bool proposed, Support[] support)
    {
        var families = support.Select(s => s.Family).Distinct().ToArray();
        int pairs = CountGapPairs(support, null, 0);
        var reduced = families.Select(f => CountGapPairs(support, f, 0)).ToArray();
        var reuse = pairs == 2 ? Enumerable.Range(1, 3).Where(fold => support.Select(s => s.Form).Distinct()
            .Any(form => DistinctPairs(support.Select(s => (s.Fold, s.Form)).Append((fold, form))) == 3)).ToArray() : [];
        var (full, safe) = GapMasks(support, families);
        return new(type, site, proposed, families.Length, pairs, reduced.DefaultIfEmpty(pairs).Min(),
            reduced.Count(n => n < pairs), reuse, GapOptions(full, safe, false), GapOptions(full, safe, true));
    }

    private static int FoldBit(int fold) => 1 << (fold - 1);

    private static int CountGapPairs(Support[] support, string? omit, int filled) => DistinctPairs(support
        .Where(s => s.Family != omit && (filled & FoldBit(s.Fold)) == 0).Select(s => (s.Fold, s.Form)));

    private static (bool[] Full, bool[] Safe) GapMasks(Support[] support, string[] families)
    {
        var full = new bool[8];
        var safe = new bool[8];
        for (int mask = 0; mask < 8; mask++)
        {
            int needed = Enumerable.Range(1, 3).Count(f => (mask & FoldBit(f)) == 0);
            full[mask] = CountGapPairs(support, null, mask) == needed;
            safe[mask] = full[mask] && families.All(f => CountGapPairs(support, f, mask) == needed);
        }
        return (full, safe);
    }

    private static int[][] GapOptions(bool[] full, bool[] safe, bool resilient)
    {
        List<int[]> best = [];
        foreach (var counts in Enumerable.Range(0, 27).Select(n => new[] { n / 9, n / 3 % 3, n % 3 }))
        {
            var folds = Enumerable.Range(1, 3).SelectMany(f => Enumerable.Repeat(f, counts[f - 1])).ToArray();
            if (best.Count > 0 && folds.Length > best[0].Length) continue;
            int mask = folds.Distinct().Sum(FoldBit);
            if (!full[mask]) continue;
            if (resilient && (!safe[mask] || folds.Any(f => counts[f - 1] == 1 && !full[mask ^ FoldBit(f)])))
                continue;
            if (best.Count > 0 && folds.Length < best[0].Length) best.Clear();
            best.Add(folds);
        }
        return best.ToArray();
    }

    private static IEnumerable<Gap> Gaps(List<DevelopmentRow> rows, WordingPlan plan)
    {
        foreach (bool proposed in new[] { false, true })
        {
            var assignment = plan.Assignments.ToDictionary(a => a.Family, a => proposed ? a.ProposedFold : a.OriginalFold);
            var groups = rows.Where(r => r.Features.ContainsKey("unflagged"))
                .SelectMany(r => r.Wordings.Where(k => k.CurrentStated).SelectMany(k => k.Forms.Select(form =>
                    (k.Type, k.Site, Edge: new Support(r.Family, assignment[r.Family], form)))))
                .ToLookup(x => (x.Type, x.Site), x => x.Edge);
            foreach (var cell in (proposed ? plan.Proposed : plan.Original).Where(c => c.UnflaggedOnly && c.CurrentStated))
            {
                var gap = MeasureGap(cell.Type, cell.Site, proposed, groups[(cell.Type, cell.Site)].Distinct().ToArray());
                if (gap.FoldPairs != cell.FoldPairs || gap.Families != cell.Families) throw new InvalidDataException();
                yield return gap;
            }
        }
    }

    private static void ReportGaps(IEnumerable<Gap> gaps)
    {
        static string Options(int[][] plans) => plans[0].Length == 0 ? "-" : string.Join("/", plans.Select(p => string.Concat(p)));
        Console.WriteLine("proposed type site families fold-pairs worst-pairs reducing-families reuse-folds complete resilient");
        foreach (var g in gaps)
            Console.WriteLine($"{g.Proposed} {g.Type} {g.Site} {g.Families} {g.FoldPairs} {g.WorstPairs} {g.ReducingFamilies} " +
                $"{(g.ReuseFolds.Length == 0 ? "-" : string.Concat(g.ReuseFolds))} {Options(g.Complete)} {Options(g.Resilient)}");
    }

    private static void GapSelfTest()
    {
        static Gap Test(params Support[] edges) => MeasureGap("Arrest", "named", false, edges);
        if (Test() is not { Families: 0, WorstPairs: 0, Complete: [[1, 2, 3]], Resilient: [[1, 1, 2, 2, 3, 3]] })
            throw new InvalidDataException();
        Support first = new("a", 1, "x"), second = new("b", 2, "y"), third = new("c", 3, "z");
        if (Test(first, second, third) is not
            { FoldPairs: 3, WorstPairs: 2, ReducingFamilies: 3, Complete: [[]], Resilient: [[1, 2, 3]] })
            throw new InvalidDataException();
        if (Test(first, first, first with { Form = "y" }, second, second with { Form = "x" }) is not
            { Families: 2, FoldPairs: 2, WorstPairs: 1, ReuseFolds: [], Complete: [[3]], Resilient: [[1, 2, 3, 3]] })
            throw new InvalidDataException();
        if (Test(first, first with { Form = "w" }, second, third with { Form = "y" }) is not
            { FoldPairs: 2, ReuseFolds: [2, 3], Complete: [[3], [2]] })
            throw new InvalidDataException();
        if (Test(first, second, third, first with { Family = "d" }, second with { Family = "e" }, third with { Family = "f" })
            is not { WorstPairs: 3, ReducingFamilies: 0, Resilient: [[]] }) throw new InvalidDataException();
    }
}
