namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

internal sealed record ClauseWindow(int Person, int SentenceIndex, string Form, string Span, bool Solo, bool Local, bool Carry, HashSet<string> Types);
