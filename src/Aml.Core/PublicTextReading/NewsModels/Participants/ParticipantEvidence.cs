namespace Aml.Core.PublicTextReading.NewsModels.Participants;

/// <summary>A person and label at an occurrence that either participant model puts at .40 or more: the answer the reading had
/// (<paramref name="Answer"/>), the earlier model's score and the current model's (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record ParticipantEvidence(int Who, string Label, int SentenceIndex, int Anchor, bool Same, bool Shared, bool Lost,
    float Answer, float Earlier, float Current)
{
    internal const float Bar = .40f;

    internal bool Answered => Answer >= Bar;

    internal bool Paired => Earlier >= Bar && Current >= Bar;

    internal float Agreement => Math.Min(Earlier, Current);
}

/// <summary>The evidence with its frame: named in the frame (<paramref name="Inside"/>), the frame crossing into the
/// sentence before, more than one trigger in it, and the clause asked again reaching .40 (<paramref name="Local"/>).</summary>
internal sealed record FramedEvidence(ParticipantEvidence Site, bool Inside, bool Cross, bool Multi, bool Local);
