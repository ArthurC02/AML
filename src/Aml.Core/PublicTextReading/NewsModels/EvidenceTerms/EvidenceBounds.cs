namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

internal static class EvidenceBounds
{
    internal const int MaxTokens = 32_768, MaxOccurrenceRows = 200_000, MaxScopeQuestions = 1_200, MaxBagInputs = 2_000, MaxClauseWindows = 480;

    internal static void Require(long size, int bound)
    {
        if (size > bound) throw new InvalidDataException($"The document is past an evidence bound: {size} over {bound}");
    }
}
