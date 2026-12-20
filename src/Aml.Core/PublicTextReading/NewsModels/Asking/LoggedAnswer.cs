using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

/// <summary>An answer as the model gave it, in <see cref="EventLabels.All"/> order; <paramref name="First"/> when it came in the first asking that held pairs.</summary>
internal sealed record LoggedAnswer(string Mention, string Sentence, bool First, float[] Probabilities);
