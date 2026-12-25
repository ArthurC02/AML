using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record ParticipantEvidence(int Who, string Label, int SentenceIndex, int Anchor, bool Same, bool Shared, bool Lost,
    float Answer, float Earlier, float Current)
{
    internal const float Bar = .40f;

    internal bool Answered => Answer >= EventAnswers.EventThresholdAsFloat;

    internal bool Paired => Earlier >= Bar && Current >= Bar;

    internal float Agreement => Math.Min(Earlier, Current);
}
