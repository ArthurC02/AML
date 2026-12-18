using Aml.Core.PublicTextReading.NewsModels.Asking;
using static Aml.Core.PublicTextReading.NewsModels.Participants.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>The 27 features of the rivals that have the label (the reading listed it for them) and of the target's own answers
/// (watchlist-and-adverse-information.md#owners).</summary>
internal static class OwnerRivalFeatures
{
    internal const int Width = 27;

    private sealed record Nearby(int[] Other, int Seen, int Count, int Shared, string[] Where);

    internal static float[] Of(OwnerFeatures reading, OwnerView v, int k, List<EventSubject> rival)
    {
        var (a, orig, places, lines) = (v.Who, v.Who.Original, v.Places, reading.Lines);
        var labels = EventLabels.All;
        var kind = EventLabels.Kind(labels[k]);
        var each = rival.Select(b =>
        {
            int same = Enumerable.Range(0, labels.Count).Count(j => j != k && orig[j] >= .4 && b.Original[j] >= .4);
            int un = Enumerable.Range(0, labels.Count).Count(j => j != k && (orig[j] >= .4 || b.Original[j] >= .4));
            int co = places.Count(j => b.Has(lines[j]));
            return (Shared: Count(same), Overlap: same / (float)Math.Max(un, 1), Named: co / (float)Math.Max(1, places.Count), Sole: Flag(co > 0 && co == places.Count),
                BestShared: co > 0 ? b.Original[k] : 0f, Weight: b.Original[k]);
        }).ToArray();
        var myLines = reading.Buckets[a];
        var nearby = rival.Select(b => new Nearby(
            [.. Enumerable.Range(0, labels.Count).Where(j => j != k && b.Original[j] >= .4)], reading.Buckets[b].Count(t => myLines.Contains(t)), reading.Buckets[b].Count,
            places.Count(j => b.Has(lines[j])), [.. b.Calls.Where(c => c.First && c.Probabilities[k] >= .4f).Select(c => c.Sentence).Distinct()])).ToArray();
        var above = v.Mine.Where(q => q.Probabilities[k] >= .4).ToArray();
        var ownSteps = orig.Where((z, j) => j != k && z >= .4f).Count();
        var events = nearby.SelectMany(z => z.Where).Distinct().ToArray();
        var similar = nearby.Where(z => z.Other.Length > 0 && z.Other.Length == ownSteps && z.Other.All(j => orig[j] >= .4)).ToArray();
        return [Max(each.Select(t => t.Shared)), Max(each.Select(t => t.Overlap)), Max(each.Select(t => t.Named)), Max(each.Select(t => t.Sole)),
            Max(each.Select(t => t.BestShared)), Max(each.Select(t => t.Weight)),
            Flag(v.Mine.Any(z => z.Probabilities[k] >= .40 && reading.Group[z.Sentence])), Flag(myLines.Any(t => reading.Group[t] && reading.ByLine[t].Length > 1)),
            Count(similar.Length), Count(similar.Count(z => z.Shared > 0)),
            Count(nearby.Count(z => z.Seen > 0)), Count(nearby.Count(z => z.Shared > 0)),
            Count(nearby.Count(z => z.Seen > 0 && z.Count == z.Seen && myLines.Count == z.Seen)),
            nearby.Select(z => z.Seen / (float)Math.Max(z.Count + myLines.Count - z.Seen, 1)).DefaultIfEmpty().Max(),
            Count(events.Length), Count(events.Count(a.Has)), Count(events.Count(t => reading.ByLine[t].Length == 0)),
            Count(events.Count(t => reading.Group[t])), Count(events.Count(t => myLines.Contains(t))),
            Count(above.Count(t => t.Probabilities[k] >= .90)), Count(above.Count(t => a.Has(t.Sentence) && reading.ByLine[t.Sentence].Length == 1)),
            Count(above.Count(t => t.Probabilities[Prior] >= .4)), Count(above.Count(t => t.Probabilities.Where((p, j) => p >= .4 && j != k).Any())),
            Count(above.Count(t => t.Probabilities.Where((p, j) => p >= .4 && j != k && EventLabels.Kind(labels[j]) == kind).Any())),
            Flag(ownSteps == 0), Flag(v.Direct.Length == 0), Flag(v.Mine.Length == 0)];
    }

    private const int Prior = OwnerFeatures.Prior;

    // The running maximum from 0, so no rival gives 0.
    private static float Max(IEnumerable<float> values) => values.Aggregate(0f, (m, x) => Math.Max(m, x));
}
