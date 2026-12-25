namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal static class SupportedEvents
{
    internal const float Agreement = .70f;

    internal static HashSet<string>[] Of(IEnumerable<FramedEvidence> evidence, int people)
    {
        var sets = Enumerable.Range(0, people).Select(_ => new HashSet<string>()).ToArray();
        foreach (var t in evidence.Where(Supported)) sets[t.Site.Who].Add(t.Site.Label);
        return sets;
    }

    internal static bool Supported(FramedEvidence t) => Basic(t.Site) || Localized(t);

    internal static bool Basic(ParticipantEvidence s) =>
        (s.Answered || s.Paired) && (!s.Lost || s.Shared || s.Same) && (s.Answered || s.Same || s.Agreement >= Agreement);

    internal static bool Localized(FramedEvidence t) => t.Inside && t.Local && (!(t.Cross || t.Multi) || t.Site.Paired);
}
