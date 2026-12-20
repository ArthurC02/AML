using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Words;

/// <summary>The path features: the word classes before the trigger and from it, and on each side the person's rank
/// and distance among the mentions (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class WordPath
{
    private const int Before = 16, After = 12;
    private const float Reach = 24f;

    internal static IEnumerable<float> Of(Word[] words, int anchor, int actor)
    {
        var centre = anchor < 0 ? 0 : anchor;
        var before = words.Where(w => w.At < centre).TakeLast(Before).ToArray();
        var after = words.Where(w => w.At >= centre && !(w.At == anchor && w.Class == WordClasses.Trigger)).Take(After).ToArray();
        return Enumerable.Repeat(0f, Before - before.Length)
            .Concat(before.Concat(after).Select(t => (float)(t.Actor == actor ? WordClasses.Own : t.Class)))
            .Concat(Enumerable.Repeat(0f, After - after.Length))
            .Concat(Side(words, centre, actor, -1)).Concat(Side(words, centre, actor, 1));
    }

    private static float[] Side(Word[] words, int centre, int actor, int sign)
    {
        var candidates = words.Where(w => w.Actor >= 0 && (w.At - centre) * sign >= 0).OrderBy(w => Math.Abs(w.At - centre)).ToArray();
        var own = Array.FindIndex(candidates, w => w.Actor == actor);
        return [own < 0 ? 0 : 1f / (own + 1), own < 0 ? 0 : 1f / (1f + Math.Abs(candidates[own].At - centre) / Reach), FeatureScales.Flag(own == 0)];
    }
}
