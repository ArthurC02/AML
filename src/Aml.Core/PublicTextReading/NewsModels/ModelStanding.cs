namespace Aml.Core.PublicTextReading.NewsModels;

public enum ModelStanding { Current, NotCurrent, Unknown }

public sealed record ModelInUse(bool KnownHere, string? Version)
{
    public ModelStanding StandingOf(string? readBy)
    {
        if (!KnownHere || readBy is null) return ModelStanding.Unknown;
        return readBy == Version ? ModelStanding.Current : ModelStanding.NotCurrent;
    }
}
