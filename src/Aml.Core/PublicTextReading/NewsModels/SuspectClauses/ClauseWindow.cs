namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

/// <summary>A suspect's own clause: <paramref name="Person"/> the entity, <paramref name="SentenceIndex"/> the sentence, <paramref name="Solo"/> no
/// other suspect named in it, <paramref name="Local"/> within the sentence, <paramref name="Carry"/> the tail of the sentence before
/// joined to a sentence naming no suspect, <paramref name="Types"/> the trigger types in it.</summary>
internal sealed record ClauseWindow(int Person, int SentenceIndex, string Form, string Span, bool Solo, bool Local, bool Carry, HashSet<string> Types);
