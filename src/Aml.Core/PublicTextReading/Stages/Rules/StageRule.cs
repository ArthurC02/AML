namespace Aml.Core.PublicTextReading.Stages.Rules;

internal sealed record StageRule<T>(string Code, Func<T, LegalStage?> Read);
