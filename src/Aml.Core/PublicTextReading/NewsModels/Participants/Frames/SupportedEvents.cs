namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

/// <summary>Per person the labels the participant evidence supports (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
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

    /// <summary>The reading's own answer or both models; not lost to a rival unless shared or in the trigger's clause; and the
    /// answer, the clause or the two models agreeing at .70.</summary>
    internal static bool Basic(ParticipantEvidence s) =>
        (s.Answered || s.Paired) && (!s.Lost || s.Shared || s.Same) && (s.Answered || s.Same || s.Agreement >= Agreement);

    /// <summary>Named in the frame and confirmed by the clause asked again; a frame across sentences or with several triggers also
    /// needs both models.</summary>
    internal static bool Localized(FramedEvidence t) => t.Inside && t.Local && (!(t.Cross || t.Multi) || t.Site.Paired);
}
