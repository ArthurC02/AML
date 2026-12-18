namespace Aml.Core.PublicTextReading.Stages.Rules;

/// <summary>Read gives the stage, or null when this rule does not speak.</summary>
internal sealed record StageRule<T>(string Code, Func<T, LegalStage?> Read);
