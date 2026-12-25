namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record FramedEvidence(ParticipantEvidence Site, bool Inside, bool Cross, bool Multi, bool Local);
