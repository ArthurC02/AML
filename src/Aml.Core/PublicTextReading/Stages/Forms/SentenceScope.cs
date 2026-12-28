namespace Aml.Core.PublicTextReading.Stages.Forms;

internal readonly record struct SentenceScope(string Text, bool Own, bool Attributable, bool Bystander, bool Unnamed = false);
