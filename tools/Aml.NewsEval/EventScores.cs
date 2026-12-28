using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal sealed partial class EventEvaluation
{
    internal static void ScoreRows(List<Doc> docs, OnnxNewsModel model, string[] args)
    {
        var owner = docs.SelectMany(d => d.People.SelectMany(p => p.Mentions.Select(m => (d.Name, m, p.Id)))).GroupBy(x => (x.Name, x.m)).ToDictionary(g => g.Key, g => g.First().Id);
        var probs = docs.SelectMany(d => d.Events.Select(e => (d.Name, e, p: model.Events([(e.Form, e.Sentence)])[0]))).ToList();
        if (args.FirstOrDefault(a => a.StartsWith("prior=")) is { } priorOption)
            _ = new System.Text.RegularExpressions.Regex(priorOption[6..]);
        var groups = probs.GroupBy(x => (x.Name, owner.GetValueOrDefault((x.Name, x.e.Mention), x.e.Mention)));
        var per = new Dictionary<string, int[]>();
        NewsGate.Counts noisy = default, maximum = default;
        foreach (var group in groups)
        {
            var gold = group.SelectMany(x => x.e.Labels.Where(x.p.ContainsKey)).ToHashSet();
            var scores = group.SelectMany(x => x.p).ToLookup(pair => pair.Key, pair => pair.Value);
            var combined = scores.Where(g => 1 - g.Aggregate(1.0, (p, q) => p * (1 - q)) >= 0.3).Select(g => g.Key).ToHashSet();
            var selected = group.SelectMany(x => x.p.Where(pair => pair.Value > 0.3f)).Select(pair => pair.Key).ToHashSet();
            noisy += NewsGate.Count(gold, combined);
            maximum += NewsGate.Count(gold, selected);
            CountLabels(per, gold, selected);
        }
        Report(noisy, maximum, per, args.Contains("perlabel"));
    }

    private static void Report(NewsGate.Counts noisy, NewsGate.Counts maximum, Dictionary<string, int[]> per, bool byLabel)
    {
        var (tp, fp, fn) = noisy;
        Console.WriteLine($"EVENTS noisy-or {0.3}: P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F3}");
        (tp, fp, fn) = maximum;
        Console.WriteLine($"EVENTS model {0.3f}: P {tp / (double)Math.Max(tp + fp, 1):F2} R {tp / (double)Math.Max(tp + fn, 1):F2} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F2}");
        if (!byLabel) return;
        foreach (var (l, c) in per.OrderByDescending(x => x.Value[0]))
            Console.WriteLine($"    {l}: gold {c[0]}, found {c[1]}, extra {c[2]}");
    }

    private static void CountLabels(Dictionary<string, int[]> per, HashSet<string> gold, HashSet<string> selected)
    {
        foreach (var label in gold.Union(selected))
        {
            var c = per.TryGetValue(label, out var a) ? a : per[label] = new int[3];
            c[0] += gold.Contains(label) ? 1 : 0;
            c[1] += gold.Contains(label) && selected.Contains(label) ? 1 : 0;
            c[2] += !gold.Contains(label) && selected.Contains(label) ? 1 : 0;
        }
    }
}
