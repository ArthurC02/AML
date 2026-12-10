namespace Aml.Core.PublicTextReading.Stages;

public sealed record StageAnswer(LegalStage Stage, string? Quote = null);

/// <summary>Given the news and the Profile's names only, never a customer field (watchlist-and-adverse-information.md#three-readers).</summary>
public interface IStageReader
{
    string Name { get; }

    /// <summary>A missing answer (unavailable, error, timeout, unreadable) throws or returns null, never a guessed stage.</summary>
    StageAnswer? Read(string text, IReadOnlyList<string> names);
}
