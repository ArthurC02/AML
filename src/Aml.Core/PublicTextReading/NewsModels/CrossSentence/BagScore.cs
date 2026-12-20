using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

/// <summary>One probability a label over a bag of a reader's logits: sigmoid(.7 · top + .3 · the mean weighted by
/// exp((logit − top) / .75)) (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
internal static class BagScore
{
    internal const int Labels = EventLabels.Count;
    private const double TopShare = .7, MeanShare = .3, Softness = .75;

    /// <summary>Each distinct input read once; null when an input is missing or a reader's answer is not <see cref="Labels"/> wide.</summary>
    internal static float[]? Read(IEnumerable<(int[] Ids, int Segment)?> inputs, Func<int[], int, float[]> reader)
    {
        var all = inputs.ToArray();
        if (all.Any(x => x is null)) return null;
        var logits = all.Select(x => x!.Value).DistinctBy(x => x.Segment + ":" + string.Join(',', x.Ids)).Select(x => reader(x.Ids, x.Segment)).ToList();
        return logits.Any(t => t.Length != Labels) ? null : Of(logits);
    }

    internal static float[] Of(IReadOnlyList<float[]> v) => v.Count == 0 ? new float[Labels] : [.. Enumerable.Range(0, Labels).Select(k => Score(v, k))];

    private static float Score(IReadOnlyList<float[]> v, int k)
    {
        float top = v.Max(t => t[k]);
        double sum = 0, total = 0;
        foreach (var scores in v)
        {
            double w = Math.Exp((scores[k] - top) / Softness);
            total += w;
            sum += w * scores[k];
        }
        return (float)(1 / (1 + Math.Exp(-(TopShare * top + MeanShare * sum / total))));
    }
}
