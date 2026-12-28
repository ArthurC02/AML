using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Words;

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
            .Concat(Side(words.Where(w => w.Actor >= 0 && w.At <= centre), centre, actor)).Concat(Side(words.Where(w => w.Actor >= 0 && w.At >= centre), centre, actor));
    }

    private static float[] Side(IEnumerable<Word> names, int centre, int actor)
    {
        var candidates = names.OrderBy(w => Math.Abs(w.At - centre)).ToArray();
        var own = Array.FindIndex(candidates, w => w.Actor == actor);
        return [own < 0 ? 0 : 1f / (own + 1), own < 0 ? 0 : 1f / (1f + Math.Abs(candidates[own].At - centre) / Reach), FeatureScales.Flag(own == 0)];
    }
}
