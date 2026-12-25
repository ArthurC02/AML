namespace Aml.Core.PublicTextReading.Stages.Forms;

internal readonly record struct ClauseScope(string Clause, bool Mine, SentenceScope Sentence, bool Bystander, bool Other, bool Unnamed);
