using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

internal sealed record PairedModels(INewsModel Events, EvidenceBounds Bounds)
{
    internal bool Complete => Events is { EventInputFits: not null, EventEvidence: not null };

    internal IEventEvidenceModels Evidence => Events.EventEvidence!;

    internal Func<string, string, bool> Fits => Events.EventInputFits!;
}
