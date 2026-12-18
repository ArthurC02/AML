namespace Aml.Core.PublicTextReading.Stages.Forms;

/// <summary><see cref="Other"/>: the clause speaks of a co-defendant; <see cref="Unnamed"/>: the text never names the person.</summary>
internal readonly record struct ClauseScope(string Clause, bool Mine, SentenceScope Sentence, bool Bystander, bool Other, bool Unnamed);
