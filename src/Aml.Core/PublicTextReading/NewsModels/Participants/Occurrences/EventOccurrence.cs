namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>A label at one trigger of a sentence (or, without its trigger, the sentence as a whole): a row a person.
/// <paramref name="SentenceIndex"/> is −1 for a sentence written more than once or not among the sentences;
/// <paramref name="Anchor"/> and <paramref name="End"/> are −1 without a trigger; <paramref name="Asked"/> holds each person's
/// questions on this sentence (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record EventOccurrence(int SentenceIndex, int Label, int[][] Asked, OccurrenceRow[] People, int Anchor, int End);
