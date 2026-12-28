using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.StageEval;
using static NewsGate;

internal sealed class ProfileEvaluation
{
    private int tp, fp, fn, n, sameStage, unfound, anyBoth, goldNone;
    private readonly Dictionary<string, int> conf = [];
    private readonly List<string> rows = [];
    internal void Run(List<Doc> docs, Func<Doc, INewsModel> ModelFor, string[] args)
    {
        var min = double.Parse(args.FirstOrDefault(a => a.StartsWith("min="))?[4..] ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
        bool includeMembers = args.Contains("profile-members");
        if (includeMembers && min != 0.4)
            throw new ArgumentException("The profile-members gate dump requires min=0.4.");
        foreach (var d in docs) ReadDocument(d, ModelFor, includeMembers, min);
        Console.WriteLine($"PROFILE: persons {n} (no gold event {goldNone}; reader gave no Profile entity {unfound}) | events P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F4} (tp {tp} fp {fp} fn {fn}) | stage same {sameStage} ({sameStage / (double)Math.Max(n, 1):F3}) | any step agrees {anyBoth} ({anyBoth / (double)Math.Max(n, 1):F3})");
        Console.WriteLine("   stage errors gold->model (6 convicted 5 acquitted 4 dismissed 3 indicted 2 wanted 1 alleged 0 none): " + string.Join(" ", conf.OrderByDescending(x => x.Value).Select(x => $"{x.Key}:{x.Value}")));
        if (args.FirstOrDefault(a => a.StartsWith("dump=")) is { } pdump) File.WriteAllLines(pdump[5..], rows);
    }
    private void ReadDocument(Doc d, Func<Doc, INewsModel> ModelFor, bool includeMembers, double min)
    {
        var before = n;
        foreach (var person in Profiles(d)) { Read(d, person, ModelFor, includeMembers, min); }
        if (includeMembers)
            rows.Add($"#\t{d.Name}\t{n - before}");
    }
    private void Read(Doc d, (Person, List<string>, HashSet<string>) person, Func<Doc, INewsModel> ModelFor, bool includeMembers, double min)
    {
        var (p, names, ids) = person;
        var gold = d.Events.Where(e => ids.Contains(d.MentionOwners.GetValueOrDefault(e.Mention, "?"))).SelectMany(e => e.Labels).ToHashSet();
        var r = NewsModelReading.Read(d.Document, names, ModelFor(d));
        var mine = r.Entities.Where(en => en.ProfileName).ToList();
        var pred = mine.SelectMany(en => en.Events.Where(v => v.Probability >= min)).Select(v => EventLabel(v)).ToHashSet();
        n++;
        if (mine.Count == 0) unfound++;
        if (gold.Count == 0) goldNone++;
        tp += gold.Intersect(pred).Count(); fp += pred.Except(gold).Count(); fn += gold.Except(pred).Count();
        int a = ReferenceStage.Rank(gold), b = ReferenceStage.Rank(pred); if (a == b) sameStage++; else conf[$"{a}->{b}"] = conf.GetValueOrDefault($"{a}->{b}") + 1;
        if ((a > 0) == (b > 0)) anyBoth++;
        var row = $"{d.Name}\t{p.Id}\t{mine.Count}\t{a}\t{b}\t{string.Join(",", gold.Order())}\t{string.Join(",", pred.Order())}";
        rows.Add(includeMembers ? $"{row}\t{string.Join(",", ids.Order(StringComparer.Ordinal))}" : row);
    }
}
