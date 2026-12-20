using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed record PairedModels(INewsModel Events, IEventEvidenceModels Evidence, EvidenceBounds Bounds);
