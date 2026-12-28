namespace Aml.Core.PublicTextReading.Stages.Forms;

internal readonly record struct ClauseScope(string Clause, bool Mine, bool Other, SentenceScope Sentence);
