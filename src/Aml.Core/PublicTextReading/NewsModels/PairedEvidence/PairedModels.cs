using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed record PairedModels(INewsModel Events, IEventEvidenceModels Evidence, EvidenceBounds Bounds);
