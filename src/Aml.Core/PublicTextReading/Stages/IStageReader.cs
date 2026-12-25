namespace Aml.Core.PublicTextReading.Stages;

public sealed record StageAnswer(LegalStage Stage, string? Quote = null);

public interface IStageReader
{
    string Name { get; }

    StageAnswer? Read(string text, IReadOnlyList<string> names);
}
