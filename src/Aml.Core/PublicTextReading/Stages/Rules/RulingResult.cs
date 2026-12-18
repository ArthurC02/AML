namespace Aml.Core.PublicTextReading.Stages.Rules;

/// <summary>Stage null: the ruling does not say; Basis null when no reader spoke.</summary>
internal readonly record struct RulingResult(bool Judgment, LegalStage? Stage, bool Defendant, string? Basis);
