using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.CrossSentence;

internal static class BagScore
{
    private const double TopShare = .7, MeanShare = .3, Softness = .75;

    internal static float[] Read(IEnumerable<(int[] Ids, int Segment)> inputs, Func<int[], int, float[]> reader) =>
        Of([.. inputs.DistinctBy(x => x.Segment + ":" + string.Join(',', x.Ids)).Select(x => reader(x.Ids, x.Segment))]);

    internal static float[] Of(IReadOnlyList<float[]> v) => v.Count == 0 ? new float[EventLabels.Count] : [.. Enumerable.Range(0, EventLabels.Count).Select(k => Score(v, k))];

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
