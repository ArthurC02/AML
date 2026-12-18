namespace Aml.Core.PublicTextReading.NewsModels.Asking;

/// <summary>The sizes past which the paired evidence is not read and the reading stays as it is without it; the reason for each is
/// in watchlist-and-adverse-information.md#decision.</summary>
internal sealed record EvidenceBounds(int Tokens, int OccurrenceRows, int ScopeQuestions, int BagInputs)
{
    internal const int MaxTokens = 32_768, MaxOccurrenceRows = 200_000, MaxScopeQuestions = 1_200, MaxBagInputs = 2_000;

    internal static readonly EvidenceBounds Default = new(MaxTokens, MaxOccurrenceRows, MaxScopeQuestions, MaxBagInputs);
}
