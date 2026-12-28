using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal sealed record OwnerView(OwnerFeatures Reading, EventSubject Who, List<EventSubject> Peers, LoggedAnswer[] Mine, LoggedAnswer[] Direct, LoggedAnswer[] Carried,
    LoggedAnswer[] Checks, List<int> Places, float[] Base);
