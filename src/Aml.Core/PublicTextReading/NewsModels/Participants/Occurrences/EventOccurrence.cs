namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal sealed record EventOccurrence(int SentenceIndex, int Label, int[][] Asked, OccurrenceRow[] People, int Anchor, int End);
