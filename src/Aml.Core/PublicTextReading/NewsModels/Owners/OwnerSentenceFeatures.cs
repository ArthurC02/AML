using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using static Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>The features of the sentence where a set of calls gave the label its highest answer; zeros without a call
/// (watchlist-and-adverse-information.md#owners).</summary>
internal static class OwnerSentenceFeatures
{
    private const int Width = 13, NoTrigger = 9999, NearTrigger = 12, FarTrigger = 40;
    private const int NotALine = -10000, NoPlace = 10000;

    internal static float[] Of(OwnerFeatures reading, OwnerView v, int k, LoggedAnswer[] records)
    {
        var best = records.MaxBy(q => q.Probabilities[k]);
        if (best == null) return new float[Width];
        var a = v.Who;
        var kind = new EventLabel(k).Kind;
        var s = best.Sentence;
        var other = reading.ByLine[s].Where(o => o != a).ToArray();
        var trial = reading.Primary[s].Where(w => !a.Forms.Contains(w.Mention)).Select(w => w.Probabilities[k]).DefaultIfEmpty().Max();
        int at = a.First(s);
        var matches = reading.Triggers[s].Where(z => z.Kind == kind).Select(z => z.At).ToArray();
        var distance = at < 0 ? NoTrigger : matches.Select(i => Math.Abs(i - at)).DefaultIfEmpty(NoTrigger).Min();
        int loc = reading.Main.GetValueOrDefault(s, NotALine);
        var away = v.Places.Select(j => Math.Abs(j - loc)).DefaultIfEmpty(NoPlace).Min();
        return [1, Flag(reading.Group[s]), Count(other.Length), Count(other.Count(o => o.Suspect)), trial, best.Probabilities[k] - trial,
            Count(matches.Length), Flag(distance <= NearTrigger), Flag(distance <= FarTrigger), Flag(away <= 1), Flag(away <= 3), Flag(other.Any(o => o.Original[k] >= EventAnswers.EventThreshold)),
            Count(s.Length / 10)];
    }
}
