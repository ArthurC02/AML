namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal static class SupportedEvents
{
    internal static HashSet<string>[] Of(IEnumerable<FramedEvidence> evidence, int people)
    {
        var sets = Enumerable.Range(0, people).Select(_ => new HashSet<string>()).ToArray();
        foreach (var t in evidence.Where(t => t.Supported)) sets[t.Site.Who].Add(t.Site.Label);
        return sets;
    }
}
