using Aml.Core.Screening.Stage;
using Aml.Core.Shared;

namespace Aml.Core.Screening;

/// <summary>
/// The stage reading: everything the source condition takes from a Profile's attached news, read once from the items'
/// texts and the Profile's names alone (nothing else of the Profile, nothing of the customer), so
/// <see cref="SourceConditions.DetermineFromReading"/> decides without the texts or the stage readers
/// (watchlist-and-adverse-information.md#three-readers, platform-contract.md#the-document-reading). Plain data: it can
/// be read elsewhere and carried as JSON.
/// </summary>
/// <param name="Stage">The stage of the Profile person across the items (<see cref="NewsStages.Read"/>).</param>
/// <param name="Basis">The code of the rule or vote that gave it; null with no basis.</param>
/// <param name="ReasonCodes">The condition reason codes the reading yields (STAGE_READERS_DISAGREE, STAGE_READER_NO_ANSWER,
/// STAGE_NEWS_ITEMS_DIFFER, STAGE_SECOND_LOOK_CONFIRMED), in that order.</param>
/// <param name="StageReaders">Each reader's result, with item numbers when there are several items; null when no model is configured.</param>
/// <param name="Relevance">The Article 22 ② facts read from the items together (<see cref="AmlRelevanceStated"/>).</param>
public sealed record NewsStageReading(
    LegalStage Stage,
    string? Basis,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<StageReaderResult>? StageReaders,
    AmlRelevanceStated Relevance)
{
    /// <summary>
    /// The reading of one Profile's attached news <paramref name="texts"/> (in file order) for the person written as
    /// <paramref name="names"/>, the models asked as the vote and the second look ask them; null with no text.
    /// </summary>
    public static NewsStageReading? Read(IReadOnlyList<string> texts, IReadOnlyList<string> names, IReadOnlyList<IStageReader> stageReaders)
    {
        if (texts.Count == 0) return null;
        // The texts and the names in their reading fold, so a direct caller reads as the Case does: the rules, the models
        // and the second look all get these forms.
        texts = [.. texts.Select(TextFolding.ForReading)];
        names = [.. names.Select(TextFolding.ForReading)];
        var relevance = AmlRelevanceStated.Read(string.Join("\n\n", texts), names);
        var ((stage, basis), codes, readers) = NewsStages.Read(texts, names, stageReaders);
        return new(stage, basis, codes, readers, relevance);
    }
}
