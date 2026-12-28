namespace Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

internal sealed record FramedEvidence(ParticipantEvidence Site, bool Inside, bool Cross, bool Multi, bool Local)
{
    internal bool Supported => Site.Supported || Localized;

    private bool Localized => Inside && Local && (!(Cross || Multi) || Site.Paired);
}
