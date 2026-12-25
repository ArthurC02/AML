namespace Aml.Core.PublicTextReading.NewsModels.Asking;

internal sealed record LoggedAnswer(string Mention, string Sentence, bool First, float[] Probabilities);
