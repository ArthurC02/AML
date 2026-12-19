namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

internal sealed record ClauseReading(ClauseWindow Window, IReadOnlyDictionary<string, float> Prob);
