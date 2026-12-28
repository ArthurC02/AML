using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal static class OwnerRivalFeatures
{
    private const double High = .90;

    private sealed record Nearby(int[] Other, int Seen, int Count, int Shared, string[] Where);

    internal static float[] Of(OwnerView v, int k, List<EventSubject> rival)
    {
        var each = rival.Select(b => Rival(v, b, k)).ToArray();
        var nearby = rival.Select(b => Near(v, b, k)).ToArray();
        return [Max(each.Select(t => t.Shared)), Max(each.Select(t => t.Overlap)), Max(each.Select(t => t.Named)), Max(each.Select(t => t.Sole)),
            Max(each.Select(t => t.BestShared)), Max(each.Select(t => t.Weight)), .. Asked(v, k, nearby), .. Events(v, nearby), .. Answered(v, k),
            Flag(OwnSteps(v, k) == 0), Flag(v.Direct.Length == 0), Flag(v.Mine.Length == 0)];
    }

    private static Nearby Near(OwnerView v, EventSubject b, int k)
    {
        var (myLines, lines) = (v.Reading.Buckets[v.Who], v.Reading.Buckets[b]);
        return new([.. Enumerable.Range(0, EventLabels.All.Count).Where(j => j != k && b.Original[j] >= EventThreshold)], lines.Count(t => myLines.Contains(t)), lines.Count,
            v.Places.Count(j => b.Has(v.Reading.Lines[j])),
            [.. b.Calls.Where(c => c.First && c.Probabilities[k] >= EventThresholdAsFloat).Select(c => c.Sentence).Distinct()]);
    }

    private static int OwnSteps(OwnerView v, int k) => v.Who.Original.Where((z, j) => j != k && z >= EventThresholdAsFloat).Count();

    private static float[] Asked(OwnerView v, int k, Nearby[] nearby)
    {
        var (reading, orig, ownSteps) = (v.Reading, v.Who.Original, OwnSteps(v, k));
        var myLines = reading.Buckets[v.Who];
        var similar = nearby.Where(z => z.Other.Length > 0 && z.Other.Length == ownSteps && z.Other.All(j => orig[j] >= EventThreshold)).ToArray();
        return [Flag(v.Mine.Any(z => z.Probabilities[k] >= EventThreshold && reading.Group[z.Sentence])), Flag(myLines.Any(t => reading.Group[t] && reading.ByLine[t].Length > 1)),
            Count(similar.Length), Count(similar.Count(z => z.Shared > 0)),
            Count(nearby.Count(z => z.Seen > 0)), Count(nearby.Count(z => z.Shared > 0)),
            Count(nearby.Count(z => z.Seen > 0 && z.Count == z.Seen && myLines.Count == z.Seen)),
            nearby.Select(z => z.Seen / (float)Math.Max(z.Count + myLines.Count - z.Seen, 1)).DefaultIfEmpty().Max()];
    }

    private static float[] Events(OwnerView v, Nearby[] nearby)
    {
        var (reading, myLines) = (v.Reading, v.Reading.Buckets[v.Who]);
        var events = nearby.SelectMany(z => z.Where).Distinct().ToArray();
        return [Count(events.Length), Count(events.Count(v.Who.Has)), Count(events.Count(t => reading.ByLine[t].Length == 0)),
            Count(events.Count(t => reading.Group[t])), Count(events.Count(t => myLines.Contains(t)))];
    }

    private static float[] Answered(OwnerView v, int k)
    {
        var (labels, kind) = (EventLabels.All, new EventLabel(k).Kind);
        var above = v.Mine.Where(q => q.Probabilities[k] >= EventThreshold).ToArray();
        return [Count(above.Count(t => t.Probabilities[k] >= High)), Count(above.Count(t => v.Who.Has(t.Sentence) && v.Reading.ByLine[t.Sentence].Length == 1)),
            Count(above.Count(t => t.Probabilities[EventLabels.PriorIndex] >= EventThreshold)), Count(above.Count(t => t.Probabilities.Where((p, j) => p >= EventThreshold && j != k).Any())),
            Count(above.Count(t => t.Probabilities.Where((p, j) => p >= EventThreshold && j != k && EventLabels.Kind(labels[j]) == kind).Any()))];
    }

    private static (float Shared, float Overlap, float Named, float Sole, float BestShared, float Weight) Rival(OwnerView v, EventSubject b, int k)
    {
        var (labels, orig, places) = (EventLabels.All, v.Who.Original, v.Places);
        int same = Enumerable.Range(0, labels.Count).Count(j => j != k && orig[j] >= EventThreshold && b.Original[j] >= EventThreshold);
        int un = Enumerable.Range(0, labels.Count).Count(j => j != k && (orig[j] >= EventThreshold || b.Original[j] >= EventThreshold));
        int co = places.Count(j => b.Has(v.Reading.Lines[j]));
        return (Count(same), same / (float)Math.Max(un, 1), co / (float)Math.Max(1, places.Count), Flag(co > 0 && co == places.Count),
            co > 0 ? b.Original[k] : 0f, b.Original[k]);
    }

    private static float Max(IEnumerable<float> values) => values.Aggregate(0f, (m, x) => Math.Max(m, x));
}
