namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

/// <summary>The evidence with its frame: named in the frame (<paramref name="Inside"/>), the frame crossing into the
/// sentence before, more than one trigger in it, and the clause asked again reaching .40 (<paramref name="Local"/>).</summary>
internal sealed record FramedEvidence(ParticipantEvidence Site, bool Inside, bool Cross, bool Multi, bool Local);
