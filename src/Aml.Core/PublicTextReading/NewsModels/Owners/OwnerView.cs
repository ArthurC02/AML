using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>What a target's rows read of its calls: the first asking's (<paramref name="Mine"/>), of them those in a sentence
/// naming it (<paramref name="Direct"/>) and the rest (<paramref name="Carried"/>), and the later askings (<paramref name="Checks"/>).</summary>
internal sealed record OwnerView(EventSubject Who, List<EventSubject> Peers, LoggedAnswer[] Mine, LoggedAnswer[] Direct, LoggedAnswer[] Carried,
    LoggedAnswer[] Checks, List<int> Places, float[] Base);
