namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

/// <summary>The sizes past which the paired evidence is not read and the reading stays as it is without it, and
/// <see cref="MaxClauseWindows"/>, a cap that cuts short instead; the reason for each is in watchlist-and-adverse-information.md#decision.</summary>
internal sealed record EvidenceBounds(int Tokens, int OccurrenceRows, int ScopeQuestions, int BagInputs)
{
    internal const int MaxTokens = 32_768, MaxOccurrenceRows = 200_000, MaxScopeQuestions = 1_200, MaxBagInputs = 2_000;
    internal const int MaxClauseWindows = 480;

    internal static readonly EvidenceBounds Default = new(MaxTokens, MaxOccurrenceRows, MaxScopeQuestions, MaxBagInputs);
}
