namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

internal sealed record EvidenceBounds(int Tokens, int OccurrenceRows, int ScopeQuestions, int BagInputs)
{
    internal const int MaxTokens = 32_768, MaxOccurrenceRows = 200_000, MaxScopeQuestions = 1_200, MaxBagInputs = 2_000;
    internal const int MaxClauseWindows = 480;

    internal static readonly EvidenceBounds Default = new(MaxTokens, MaxOccurrenceRows, MaxScopeQuestions, MaxBagInputs);
}
