namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

internal sealed record EventClaim(EventLabel Label, int[] Actors)
{
    internal bool Of(int entity) => Actors.Contains(entity);
}
