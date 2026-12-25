namespace Aml.Core.PublicTextReading.Stages.Rules;

internal readonly record struct RulingResult(bool Judgment, LegalStage? Stage, bool Defendant, string? Basis);
